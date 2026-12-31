using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Network.Structures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using SentinelCore;

namespace SentinelExchange;

internal sealed partial class Feature
{
    private readonly IObjectTable? objects;
    private readonly Dictionary<uint,int> fares=[];
    private sealed record Quote(uint Item,uint Price,uint Stack,bool Hq,long Time,int Request);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint,bool),Quote> marketPrices=[];
    private bool ivl;
    private uint markItem,markNpc,markShop;
    private long markUntil,watchAt,faresAt,travelReadAt;
    private uint lastWorld,vendorZone;
    private FareApproval? approval;
    private readonly VendorTravel vendorTravel=new();
    private string tooltip="";
    private uint tooltipId;
    private string[] supplement=[];
    private uint supplementItem,supplementNpc;

    private void RegisterVendors(IContextMenu? menus,IMarketBoard? market)
    {
        if(menus!=null)
        {
            menus.OnMenuOpened+=VendorMenu;
            releases.Push(()=>menus.OnMenuOpened-=VendorMenu);
        }
        if(market!=null)
        {
            market.OfferingsReceived+=ObservePrices;
            releases.Push(()=>market.OfferingsReceived-=ObservePrices);
        }
    }
    private void ResetVendors()
    {
        markItem=markNpc=markShop=lastWorld=tooltipId=vendorZone=supplementItem=supplementNpc=0;
        watchAt=faresAt=markUntil=travelReadAt=0;
        approval=null;
        vendorTravel.Reset();
        marketPrices.Clear();
        fares.Clear();
        materialSession=null;
        supplement=[];
        ResetSources();
    }
    private void ObservePrices(IMarketBoardCurrentOfferings offers)
    {
        // No seller, character or retainer data, and no network queries. Treat the packet as a sample.
        if(disposed || offers.ItemListings.Count>100)return;
        long now=Environment.TickCount64;
        foreach(var l in offers.ItemListings)
        {
            if(l.ItemId==0 || l.PricePerUnit==0 || l.ItemQuantity==0 || l.OnMannequin)continue;
            var quote=new Quote(l.ItemId,l.PricePerUnit,l.ItemQuantity,l.IsHq,now,offers.RequestId);
            if(marketPrices.Count>=128)marketPrices.Clear();
            marketPrices.AddOrUpdate((l.ItemId,l.IsHq),quote,(_,prior)=>
                prior.Request==quote.Request && prior.Price<=quote.Price && now-prior.Time<5000 ? prior:quote);
        }
    }
    private string Comparison(Offer o)
    {
        if(!marketPrices.TryGetValue((o.Item,o.Hq),out var q) || Environment.TickCount64-q.Time>120000)return "";
        string vs=o.Simple && o.Prices[0].Item==1?$" · vendor {(decimal)o.Prices[0].Cost/o.Yield:N1} each":"";
        return $"Market sample · {q.Price:N0} each × {q.Stack} before tax{vs}";
    }

    private void RefreshVendors(long now)
    {
        if(vendorTravel.Active && now>=travelReadAt)
        {
            travelReadAt=now+200;
            bool ready=Ready && objects?.LocalPlayer is {IsTargetable:true,IsCasting:false} && LifestreamReady();
            if(vendorTravel.Update(now,client?.TerritoryType??0,ready))
                Tell("Teleport unconfirmed. Check your location before retrying.");
            if(!vendorTravel.Active)watchAt=rankAt=faresAt=0;
        }
        uint zone=client?.TerritoryType??0;
        if(zone!=vendorZone)
        {
            vendorZone=zone;
            watchAt=rankAt=faresAt=0;
            fares.Clear();
            approval=null;
        }
        if(watchAt>now)return;
        watchAt=now+1500;
        uint world=objects?.LocalPlayer?.CurrentWorld.RowId??0;
        if(lastWorld!=world)
        {
            lastWorld=world;
            marketPrices.Clear();
            fares.Clear();
            markNpc=0;
            approval=null;
            rankAt=faresAt=0;
        }
        bool previousIvl=ivl;
        try { ivl=pi?.GetIpcSubscriber<uint,bool>("ItemVendorLocation.HasVendors").HasFunction==true; }
        catch { ivl=false; }
        if(previousIvl!=ivl)
        {
            supplementItem=supplementNpc=0;
            supplement=[];
            rankAt=0;
        }
        if(ivl)markNpc=0;
        if(Ready && loaded && wantedUntil>=now && now>=faresAt)
        {
            faresAt=now+10000;
            ReadFares();
            rankAt=0;
        }
        if(Ready && loaded && inFlight==null && Book is {} book &&
            book.History.Values.LastOrDefault(r=>r.Material && r.Review && Clock()-r.At<TimeSpan.FromMinutes(5)) is {} ticket)
            TryReconcile(book,ticket);
    }
    private unsafe void ReadFares()
    {
        fares.Clear();
        if(!CanStart)return;
        try
        {
            var telepo=Telepo.Instance();
            if(telepo==null)return;
            telepo->UpdateAetheryteList();
            foreach(var entry in telepo->TeleportList)
                if(entry.SubIndex==0 && entry.AetheryteId>0 && entry.GilCost<=int.MaxValue &&
                    entry.Plot==0 && entry.Ward==0 && !entry.IsSharedHouse && !entry.IsApartment)
                    fares[entry.AetheryteId]=(int)entry.GilCost;
        }
        catch {fares.Clear();}
    }

    private bool LifestreamReady()
    {
        try
        {
            var gate=pi?.GetIpcSubscriber<bool>("Lifestream.IsBusy");
            return gate?.HasFunction==true && !gate.InvokeFunc();
        }
        catch{return false;}
    }

    private void Travel(Seller n)
    {
        var previous=approval;
        approval=null;
        uint origin=client?.TerritoryType??0,world=objects?.LocalPlayer?.CurrentWorld.RowId??0;
        if(pi==null || !CanStart || !n.Fixed || n.Teleport==0 || origin==n.Territory || world==0 ||
            objects?.LocalPlayer is not {IsTargetable:true,IsCasting:false} || vendorTravel.Active ||
            inFlight!=null || auto || !TravelReleased() || SentinelActivityLease.CurrentOwner.Length>0)
        { Tell("Finish other activity or travel first.");return; }
        if(!LifestreamReady()){Tell("Lifestream is busy or unavailable.");return;}
        ReadFares();
        rankAt=0;
        if(!fares.TryGetValue(n.Teleport,out int cost)){Tell("Aetheryte unavailable. Check attunement.");return;}
        long now=Environment.TickCount64;
        if(previous?.Matches(n,origin,world,cost,now)!=true)
        {
            approval=new(n,origin,world,cost,now+8000);
            Tell($"Confirm travel to {n.Travel} for up to {cost:N0} gil.");
            return;
        }
        stock=Capture();
        if(Funds(1) is not int gil || gil<cost || cost>0 && Book?.Budgets.GetValueOrDefault(1u) is {} budget && !budget.Allows(gil,cost))
        {Tell("Check your wallet and gil reserve.");return;}
        try
        {
            if(vendorTravel.TryStart(n.Territory,now,()=>CanAct && client?.TerritoryType==origin &&
                objects?.LocalPlayer?.CurrentWorld.RowId==world && inFlight==null && !auto && LifestreamReady() &&
                pi.GetIpcSubscriber<uint,byte,bool>("Lifestream.Teleport").InvokeFunc(n.Teleport,0)))
            {Locate(n,true);Tell("Teleport requested. Follow the flag to the merchant.");return;}
        }
        catch { }
        Tell("Teleport unavailable. Check Lifestream and attunement.");
    }

    internal static uint ItemId(ulong raw)=>raw switch
    {
        >0 and <500000=>(uint)raw,
        >500000 and <1000000=>(uint)raw-500000,
        >1000000 and <1500000=>(uint)raw-1000000,
        _=>0
    };
    private bool OpenVendors(uint id)
    {
        if(ItemId(id)==0 || !Live || framework?.IsInFrameworkUpdateThread!=true)return false;
        return commands?.ProcessCommand($"/sexchange vendors {ItemId(id)}")==true;
    }
    private unsafe void VendorMenu(IMenuOpenedArgs args)
    {
        if(!Live || Book?.ContextVendors!=true || gui==null || ivl)return;
        try { if(pi?.GetIpcSubscriber<uint,bool>("ItemVendorLocation.HasVendors").HasFunction==true)return; }
        catch { }
        uint item=0;
        if(args.Target is MenuTargetInventory inventoryTarget && inventoryTarget.TargetItem is {} target)
            item=ItemId(target.ItemId);
        else if(args.Target is MenuTargetDefault {TargetContentId:0} && args.AddonName is
            "RecipeNote" or "RecipeTree" or "RecipeMaterialList" or "GatheringNote" or "GatheringMasterpiece" or
            "ChatLog" or "ItemSearch" or "ItemSearchResult" or "CharacterInspect" or "Character" or "FreeCompanyChest" or
            "Shop" or "ShopExchangeItem" or "InclusionShop" or "GrandCompanyExchange" or "ShopExchangeCurrency" or
            "ItemDetail" or "MiragePrismPrismBoxCrystallize" or "HousingGoods" or "Tryon" or "MateriaAttach")
        {
            item=ItemId(gui.HoveredItem);
            if(args.AddonName=="ItemSearch" && AgentContext.Instance()!=null)
                item=ItemId((uint)AgentContext.Instance()->UpdateCheckerParam);
            if(args.AddonName=="RecipeNote" && gui.FindAgentInterface("RecipeNote").Address is var address && address!=0)
                item=ItemId(((AgentRecipeNote*)address)->ContextMenuResultItemId);
        }
        if(item==0 || data==null || !data.GetExcelSheet<Item>().TryGetRow(item,out _))return;
        var owner=character;
        args.AddMenuItem(new MenuItem{Name="Sentinel",IsSubmenu=true,IsEnabled=true,OnClicked=menu=>
            menu.OpenSubmenu([new MenuItem{Name="Find Vendors",IsEnabled=true,
                OnClicked=_=>{if(owner==character)OpenVendors(item);}}])});
    }

    // Optional IVL v3 map coordinates never become native world positions or automatic order targets.
    private void Supplement(uint id,uint npc)
    {
        if(id==supplementItem && npc==supplementNpc)return;
        supplementItem=id;supplementNpc=npc;supplement=[];
        if(!ivl || pi==null || data==null)return;
        try
        {
            if(npc!=0)
            {
                var items=pi.GetIpcSubscriber<uint,List<uint>?>("ItemVendorLocation.GetVendorItems").InvokeFunc(npc);
                var at=pi.GetIpcSubscriber<uint,(uint Territory,uint Map,float X,float Y,bool Housing)?>("ItemVendorLocation.GetVendorLocation.V2").InvokeFunc(npc);
                if(items!=null)supplement=[$"IVL · {items.Count:N0} items · "+(at is {} v?Where(v.Territory,v.Map,v.X,v.Y,v.Housing):"No location")];
                return;
            }
            if(id==0 || !pi.GetIpcSubscriber<uint,bool>("ItemVendorLocation.HasVendors").InvokeFunc(id))return;
            var rows=pi.GetIpcSubscriber<uint,List<(uint Npc,uint Territory,uint Map,float X,float Y,bool Housing)>?>(
                "ItemVendorLocation.GetItemVendors.V2").InvokeFunc(id);
            if(rows!=null)supplement=rows.Distinct().Take(4).Select(v=>"IVL · "+
                (data.GetExcelSheet<ENpcResident>().GetRowOrDefault(v.Npc)?.Singular.ExtractText()??$"NPC #{v.Npc}")+
                " · "+Where(v.Territory,v.Map,v.X,v.Y,v.Housing)).ToArray();
        }
        catch {supplement=["Item Vendor Location data unavailable. Showing Exchange results."];}
        string Where(uint t,uint map,float x,float y,bool housing)=>housing?"Housing":t==0?"Non-fixed":
            $"{data.GetExcelSheet<TerritoryType>().GetRowOrDefault(t)?.PlaceName.ValueNullable?.Name.ExtractText()} · Map {map} · {x:F1}, {y:F1}";
    }
    private void OpenIvl(uint item)
    {
        try {pi?.GetIpcSubscriber<uint,object?>("ItemVendorLocation.OpenVendorResults").InvokeFunc(item);}
        catch {Tell("Item Vendor Location isn't responding.");}
    }

    private unsafe void DrawVendorHints()
    {
        if(ivl || gui==null || gui.GameUiHidden)return;
        if(Book?.VendorTooltips==true)
        {
            uint id=ItemId(gui.HoveredItem);
            if(id!=tooltipId)
            {
                tooltipId=id;
                tooltip=db.ByItem.TryGetValue(id,out var offers)
                    ? $"{offers.Length} vendor offers · "+PriceText(offers[0])+" · "+offers[0].Store : "";
            }
            if(id!=0 && tooltip.Length!=0 && Visible("ItemDetail"))
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(tooltip);
                ImGui.EndTooltip();
            }
        }
        if(markNpc==0 || objects==null || Environment.TickCount64>markUntil)return;
        var dl=ImGui.GetForegroundDrawList();
        const uint color=0xffbedc52;
        foreach(var obj in objects)
            if(obj.ObjectKind==Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc && obj.BaseId==markNpc &&
                gui.WorldToScreen(obj.Position+new Vector3(0,2,0),out var at,out bool visible) && visible)
            {
                dl.AddCircle(at,14,color,24,3);
                dl.AddText(at+new Vector2(18,-7),color,db.Name(markItem));
            }
        if(!Visible("Shop") || !ActiveVendor(markNpc,markShop,markShop))return;
        var window=gui.GetAddonByName<AddonShop>("Shop");
        var shop=AgentShop.Instance();
        if(window==null || !window->IsReady || window->BuyList==null || shop==null || !shop->IsAgentActive() ||
            shop->AddonId!=window->Id || shop->ItemReceive==null || shop->ItemReceiveCount is <=0 or >60 ||
            window->BuyList->GetItemCount()!=shop->ItemReceiveCount)return;
        for(int i=0;i<shop->ItemReceiveCount;i++)
        {
            if(shop->ItemReceiveSpan[i].ItemId!=markItem)continue;
            var row=window->BuyList->GetItemRenderer(i);
            if(row==null || row->OwnerNode==null || !row->OwnerNode->IsVisible())continue;
            var node=row->OwnerNode;
            var start=ImGui.GetMainViewport().Pos+new Vector2(node->ScreenX,node->ScreenY);
            var end=start+new Vector2(node->Width*node->GetScaleX(),node->Height*node->GetScaleY());
            dl.AddRectFilled(start,end,0x50bedc52,4);
            dl.AddRect(start,end,color,4);
        }
    }
}
