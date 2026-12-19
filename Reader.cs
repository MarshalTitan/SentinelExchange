using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using System.Diagnostics;

namespace SentinelExchange;

internal sealed partial class Feature
{
    internal Catalog db = new();
    internal Snapshot stock = new();
    private readonly CancellationTokenSource stopping = new();
    private Task<Catalog>? load;
    private bool loaded, failed, dirty=true;
    private long wantedUntil, nextRead, nextUnlock;
    private int scan;
    internal readonly Dictionary<uint,bool> owned=[];
    private static readonly GameInventoryType[] PagesInBag=[GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4];

    internal void Fixture(Catalog catalog, Snapshot readings)
    {
        db=catalog;
        stock=readings;
        loaded=dirty=true;
    }
    private bool Ready => Live && client!.TerritoryType!=0 && !client.IsPvP && conditions!=null
        && !conditions[ConditionFlag.BetweenAreas] && !conditions[ConditionFlag.BetweenAreas51];
    private bool CanStart => Ready && !conditions![ConditionFlag.Crafting] && !conditions[ConditionFlag.Gathering] &&
        !conditions[ConditionFlag.InCombat] && !conditions[ConditionFlag.DutyRecorderPlayback] &&
        !conditions[ConditionFlag.WatchingCutscene] && !conditions[ConditionFlag.OccupiedInCutSceneEvent] &&
        !conditions[ConditionFlag.Unconscious] && !conditions[ConditionFlag.Mounted];

    private static unsafe Dictionary<uint,uint> Special()
    {
        var cm=CurrencyManager.Instance();
        var result=new Dictionary<uint,uint>();
        if(cm!=null) for(byte i=1;i<=7;i++)
        {
            var id=cm->GetItemIdBySpecialId(i);
            if(id>0 && id<500000)result[i]=id;
        }
        return result;
    }
    private void Scan(long ms)
    {
        if(data==null)return;
        if(!Ready)
        {
            if(stock.Ready){stock=new();owned.Clear();scan=0;nextRead=nextUnlock=0;dirty=true;}
            return;
        }
        if(ms>wantedUntil && inFlight==null && !auto && Book?.Overlay!=true)return;
        if(!loaded)
        {
            if(failed)return;
            if(load==null)
            {
                var special=Special();
                if(special.Count==0)return;
                var token=stopping.Token;
                load=Task.Run(()=>Catalog.Build(data,special,token),token);
            }
            if(!load.IsCompleted)return;
            if(!load.IsCompletedSuccessfully){_=load.Exception;failed=true;return;}
            db=load.Result;loaded=dirty=true;nextRead=0;
        }
        if(ms>=nextRead)
        {
            nextRead=ms+2500;
            stock=Capture();
            dirty=true;
        }
        if(ms<nextUnlock || db.Rewards.Length==0)return;
        var t=Stopwatch.GetTimestamp();
        for(int i=0;i<100 && Stopwatch.GetElapsedTime(t).TotalMilliseconds<.4;i++)
        {
            uint id=db.Rewards[scan];
            if(db.Goods[id].Action>0)ReadOwnership(id);
            if(++scan==db.Rewards.Length)
            {
                scan=0;nextUnlock=ms+15000;dirty=true;break;
            }
        }
    }

    private bool? ReadOwnership(uint id)
    {
        try
        {
            if(Ready && data!=null && unlocks!=null && data.GetExcelSheet<Item>().TryGetRow(id,out var g) && unlocks.IsItemUnlockable(g))
                return owned[id]=unlocks.IsItemUnlocked(g);
        }
        catch { }
        owned.Remove(id);
        return null;
    }

    private unsafe Snapshot Capture()
    {
        var s=new Snapshot();
        if(!Ready||inventory==null)return s;
        try
        {
            var cm=CurrencyManager.Instance();
            var inv=InventoryManager.Instance();
            if(inv==null||cm==null)return s;
            foreach(var page in PagesInBag)
            {
                var items=inventory.GetInventoryItems(page);
                if(items.Length!=35)return s;
                foreach(ref readonly var slot in items)
                {
                    if(slot.IsEmpty){s.Free++;continue;}
                    var id=slot.BaseItemId;
                    if(id==0||slot.Quantity<=0)return s;
                    s.Bags[id]=checked(s.Held(id)+slot.Quantity);
                    if(slot.IsCollectable)
                    {
                        if(!s.Ratings.TryGetValue(id,out var ratings))s.Ratings[id]=ratings=[];
                        ratings.Add((int)slot.SpiritbondOrCollectability);
                    }
                    else if(slot.IsHq)s.Hq[id]=s.Hq.GetValueOrDefault(id)+slot.Quantity;
                    else
                    {
                        s.Nq[id]=s.Nq.GetValueOrDefault(id)+slot.Quantity;
                        if(db.Goods.TryGetValue(id,out var info))
                            s.Slack[id]=s.Slack.GetValueOrDefault(id)+Math.Max(0,info.Stack-slot.Quantity);
                    }
                }
            }
            foreach(var id in db.Currencies)
            {
                if(id==1){s.Wallet[id]=checked((int)inv->GetGil());s.Caps[id]=999999999;continue;}
                if(id is >=20 and <=22)
                {
                    var gc=(byte)(id-19);
                    if(player!.GrandCompany.RowId==gc)
                    {
                        s.Wallet[id]=(int)inv->GetCompanySeals(gc);
                        var cap=inv->GetMaxCompanySeals(gc);
                        if(cap>0)s.Caps[id]=(int)cap;
                    }
                    continue;
                }
                if(cm->HasItem(id))
                {
                    var count=cm->GetItemCount(id);
                    if(count<=int.MaxValue)s.Wallet[id]=(int)count;
                    if(cm->IsItemLimited(id) && cm->GetItemMaxCount(id) is >0 and <=int.MaxValue)
                        s.Caps[id]=(int)cm->GetItemMaxCount(id);
                }
                else if(db.Tomes.Contains(id))s.Wallet[id]=checked((int)inv->GetTomestoneCount(id));
                else if(id==27)s.Wallet[id]=checked((int)inv->GetAlliedSeals());
                else if(id<100 || db.Goods[id].Category==db.CurrencyCategory)
                {
                    var count=inv->GetInventoryItemCount(id,false,false,false);
                    if(count>=0)s.Wallet[id]=count;
                }
                else s.Wallet[id]=s.Nq.GetValueOrDefault(id);
            }
            s.Ready=true;
        }
        catch {return new();}
        return s;
    }

    private static int Number(AtkValue v) => v.Type switch
    {
        AtkValueType.Int=>v.Int, AtkValueType.UInt when v.UInt<=int.MaxValue=>(int)v.UInt,_=>-1
    };

    private unsafe bool Appraiser(Receipt r,bool submit)
    {
        if(!CanStart || gui==null || !Policy.CanSubmitAppraisal(r,db,stock) ||
            gui.GetAddonByName("SelectYesno").IsVisible || gui.GetAddonByName("InputNumeric").IsVisible ||
            gui.GetAddonByName("SelectString").IsVisible)return false;
        var events=EventFramework.Instance();
        if(events==null)return false;
        var shop=events->GetEventHandlerById(r.Shop);
        if(shop==null || shop->EventGameObject==null || shop->GetEventId().Id!=r.Shop)return false;
        var window=gui.GetAddonByName<AtkUnitBase>("CollectablesShop");
        if(window==null || !window->IsReady||!window->IsVisible)return false;
        var node=window->GetNodeById(28);
        if(node==null || node->Type!=(NodeType)1028)return false;
        var tree=node->GetAsAtkComponentTreeList();
        if(tree==null||tree->Items.Count is <=0 or >512 || tree->SelectedItemIndex<0||
           tree->SelectedItemIndex>=tree->GetItemCount()||tree->GetItemDisabledState(tree->SelectedItemIndex))return false;
        var selected=tree->GetItemRenderer(tree->SelectedItemIndex);
        if(selected==null)return false;
        var matches=0;
        for(int i=0; i<tree->Items.Count; i++)
        {
            var entry=tree->Items[i].Value;
            if(entry==null||entry->Renderer!=selected)continue;
            if(entry->IsHidden || entry->UIntValues.Count==0||entry->StringValues.Count<1||entry->StringValues[0].Value==null ||
                entry->Type is TreeListItemType.Group or TreeListItemType.SectionHeader)return false;
            var label=Dalamud.Game.Text.SeStringHandling.SeString.Parse(entry->StringValues[0].Value).TextValue.Trim();
            if(!string.Equals(db.Name(r.Item).Trim(),label,StringComparison.Ordinal))return false;
            matches++;
        }
        var cm=CurrencyManager.Instance();
        if(matches!=1||cm==null||!cm->HasItem(r.Currency)||!cm->IsItemLimited(r.Currency)||
            cm->GetItemCount(r.Currency)!=r.Funds||cm->GetItemMaxCount(r.Currency)!=r.Cap)return false;
        if(submit)
        {
            // Submit the already selected item only. Never select a tab or acknowledge a prompt.
            AtkValue* args=stackalloc AtkValue[2];
            args[0]=new(){Type=AtkValueType.Int,Int=15};
            args[1]=new(){Type=AtkValueType.UInt,UInt=0};
            window->FireCallback(2,args,true);
        }
        return true;
    }
    private unsafe bool Vendor(Receipt r, bool submit)
    {
        if(r.TurnIn)return Appraiser(r,submit);
        if(!CanStart || gui==null || !db.ByKey.TryGetValue(r.Offer,out var o) || !o.Simple || o.Yield!=1 ||
           r.Requested is <1 or >99 || r.Expected!=(long)o.Prices[0].Cost*r.Requested ||
           gui.GetAddonByName("ShopExchangeItemDialog").IsVisible || gui.GetAddonByName("SelectYesno").IsVisible ||
           gui.GetAddonByName("InputNumeric").IsVisible || gui.GetAddonByName("SelectString").IsVisible)return false;
        if(o.Gil&&r.Currency==1)
        {
            var addon=gui.GetAddonByName<AddonShop>("Shop");
            if(addon==null||!addon->IsReady||!addon->IsVisible)return false;
            var events=EventFramework.Instance();
            if(events==null)return false;
            var shop=(ShopEventHandler*)events->GetEventHandlerById(o.Shop);
            if(shop==null||shop->VirtualTable!=ShopEventHandler.StaticVirtualTablePointer||
                shop->GetEventId().Id!=o.Shop||shop->EventGameObject==null||shop->CurrentMode!=1||
                shop->WaitingForTransactionToFinish||shop->WaitingForSellConfirm||shop->BuybackTabActive||
                shop->IsTradingWithRetainer||shop->StartingBuy||shop->StartingSell||shop->NeedSorting||
                shop->VisibleItemsCount is <=0 or >60||shop->ItemsCount is <=0 or >60)return false;
            var proxy=ShopEventHandler.AgentProxy.Instance();
            if(proxy==null||proxy->Handler!=shop||proxy->AddonId!=addon->Id)return false;
            var agent=AgentShop.Instance();
            if(agent==null||!agent->IsAddonShown()||!agent->IsAgentActive()||agent->ItemReceive==null||
                agent->ItemReceiveCount!=shop->VisibleItemsCount)return false;
            int index=-1;
            for(int i=0;i<shop->VisibleItemsCount;i++)
            {
                int row=shop->VisibleItems[i];
                if(row<0||row>=shop->ItemsCount)return false;
                ref var offer=ref shop->Items[row];
                if(offer.ItemId!=r.Item)continue;
                if(index!=-1||offer.IsHQ||offer.PriceBuy!=o.Prices[0].Cost||agent->ItemReceiveSpan[i].ItemId!=r.Item||
                   offer.StackSize<r.Requested||offer.IsUnique&&(offer.NumOwned>0||r.Requested!=1))return false;
                index=i;
            }
            if(index<0)return false;
            if(submit)
            {
                // Use the visible index on the live addon. The handler's internal order can differ.
                AtkValue* args=stackalloc AtkValue[3];
                args[0]=new(){Type=AtkValueType.Int,Int=0};
                args[1]=new(){Type=AtkValueType.Int,Int=index};
                args[2]=new(){Type=AtkValueType.Int,Int=r.Requested};
                addon->FireCallback(3,args,false);
            }
            return true;
        }
        if(!db.Inclusion.TryGetValue(o.Shop,out var sellers)||!db.Scrips.Contains(r.Currency))return false;
        var inc=gui.GetAddonByName<AddonInclusionShop>("InclusionShop");
        if(inc==null||!inc->IsReady||!inc->IsVisible||inc->AtkValues==null||inc->AtkValuesCount<299)return false;
        var menu=AgentInclusionShop.Instance();
        if(menu==null||!menu->IsAddonShown()||!menu->IsAgentActive()||menu->Data==null||
           !menu->Data->IsShopReady||menu->Data->NeedsAddonRefresh||!sellers.Contains(menu->Data->InclusionShopId))return false;
        var rows=inc->TypedAtkValues;
        int count=Number(rows->ItemCount), match=-1;
        if(count is <1 or >60||inc->AtkValuesCount<299+18*count)return false;
        for(int i=0;i<count;i++)
        {
            ref var row=ref rows->Items[i];
            if(Number(row.ItemId)!=r.Item)continue;
            if(match!=-1||Number(row.GiveCount)!=1||Number(row.GiveItemId[0])!=r.Currency||
                Number(row.GiveAmount[0])!=o.Prices[0].Cost||Number(row.MaxAmount)<r.Requested||
                Number(row.Stacksize)!=1||Number(row.Index)!=i)return false;
            match=i;
        }
        if(match<0)return false;
        // Only initiate the exact visible purchase. Never acknowledge a separate confirmation dialog.
        if(submit)
        {
            AtkValue* args=stackalloc AtkValue[3];
            args[0]=new(){Type=AtkValueType.Int,Int=14};
            args[1]=new(){Type=AtkValueType.Int,Int=match};
            args[2]=new(){Type=AtkValueType.Int,Int=r.Requested};
            inc->FireCallback(3,args,false);
        }
        return true;
    }

    private unsafe void Locate(Seller vendor,bool flag)
    {
        if(!Live||gui==null||vendor.Map==0||vendor.Territory==0)return;
        try
        {
            if(!gui.OpenMapWithMapLink(vendor.Territory,vendor.Map,vendor.World)){Tell("Map unavailable.");return;}
            if(!flag)return;
            var agent=AgentMap.Instance();
            if(agent!=null)agent->SetFlagMapMarker(vendor.Territory,vendor.Map,vendor.World);
        }
        catch { Tell("The map could not be opened."); }
    }
}
