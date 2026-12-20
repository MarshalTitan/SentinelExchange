using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace SentinelExchange;

// Only a single, live Workshop request can move the two menus or buy a row.
// Never persist dialog authority or replay a callback after a timeout.
internal sealed class RestockSelection
{
    private Guid ticket;
    private ushort window;
    private long settle;
    private bool categorySent,tabSent;
    internal bool Ready(Guid id,ushort addon,long now)
    {
        if(id==Guid.Empty || addon==0)return false;
        if(ticket!=id)
        {
            ticket=id;
            window=addon;
            categorySent=tabSent=false;
            settle=0;
        }
        return window==addon && now>=settle;
    }
    internal bool Move(bool category,long now)
    {
        if(now<settle || tabSent || category && categorySent)return false;
        if(category)categorySent=true;
        else tabSent=true;
        settle=now+500;
        return true;
    }
}

internal readonly record struct RestockLine(uint Item,int Yield,int Prices,int Currency,int Cost,int Maximum)
{
    internal bool Matches(Receipt r) => Item==r.Item && Yield==1 && Prices==1 && Currency==r.Currency &&
        Cost>0 && r.Requested is >=1 and <=99 && Maximum>=r.Requested && r.Reserve>=0 &&
        (long)Cost*r.Requested==r.Expected && r.Expected==r.Limit && (long)r.Funds-r.Expected>=r.Reserve;
}

internal sealed partial class Feature
{
    private const uint ScripDesk=3801094;
    private readonly RestockSelection restockMenus=new();
    private (Guid Id,ushort Shop,int Row,ushort Dialog,long Expires)? restockPrompt;

    internal static bool SupportsRestock(Catalog catalog,Offer o) =>
        o.Simple && !o.Gil && o.Yield==1 && o.Item!=o.Prices[0].Item &&
        catalog.Goods.TryGetValue(o.Item,out var item) && item is {Stack:>1,Unique:false,Action:0} &&
        catalog.Scrips.Contains(o.Prices[0].Item) &&
        catalog.Inclusion.TryGetValue(o.Shop,out var shops) && shops.Contains(ScripDesk);

    private bool RestockBlocked() => gui==null || gui.GetAddonByName("SelectYesno").IsVisible ||
        gui.GetAddonByName("SelectString").IsVisible || gui.GetAddonByName("InputNumeric").IsVisible ||
        gui.GetAddonByName("ShopExchangeCurrencyDialog").IsVisible || gui.GetAddonByName("Talk").IsVisible;

    private static unsafe bool ActiveVendor(uint npc,uint shop,uint parent)
    {
        var events=EventFramework.Instance();
        if(events==null)return false;
        // The pre-handler may own the NPC while its InclusionShop is open.
        foreach(uint id in (ReadOnlySpan<uint>)[shop,parent])
        {
            var handler=events->GetEventHandlerById(id);
            if(handler!=null && handler->GetEventId().Id==id &&
                (handler->EventGameObject!=null && handler->EventGameObject->BaseId==npc ||
                 handler->SceneGameObject!=null && handler->SceneGameObject->BaseId==npc))return true;
            if(events->EventState1.EventId.Id==id && MatchingNpc(events->EventState1.ObjectId) ||
               events->EventState2.EventId.Id==id && MatchingNpc(events->EventState2.ObjectId))return true;
        }
        return false;

        bool MatchingNpc(GameObjectId id)
        {
            var manager=GameObjectManager.Instance();
            if(manager==null || id.Id==0)return false;
            var obj=manager->Objects.GetObjectByGameObjectId(id);
            return obj!=null && obj->BaseId==npc;
        }
    }

    // Look up the SpecialShop in the sheet. Hidden categories and locked tabs
    // change the visible indices, so never send the sheet index as a UI index.
    private bool RestockPage(uint shop,out uint series,out int sub)
    {
        series=0;
        sub=-1;
        if(data==null || !data.GetExcelSheet<InclusionShop>().TryGetRow(ScripDesk,out var desk))return false;
        foreach(var category in desk.Category)
            if(category.RowId!=0 && category.ValueNullable is {} cat && cat.InclusionShopSeries.ValueNullable is {} rows)
                foreach(var row in rows)
                    if(row.SpecialShop.RowId==shop)
                    {
                        if(sub>=0)return false;
                        series=row.RowId;
                        sub=row.SubrowId;
                    }
        return series!=0 && sub is >=0 and <60;
    }

    private static unsafe void RestockMenu(AddonInclusionShop* addon,int command,int visible)
    {
        AtkValue* args=stackalloc AtkValue[2];
        args[0]=new(){Type=AtkValueType.Int,Int=command};
        args[1]=new(){Type=AtkValueType.UInt,UInt=(uint)visible};
        addon->FireCallback(2,args,false);
    }

    private unsafe bool RestockRow(Receipt r,bool navigate,long now,out AddonInclusionShop* addon,out int index)
    {
        index=-1;
        addon=null;
        if(inFlight!=r || !lease.IsHeld || !CanStart || client?.TerritoryType!=156 || gui==null ||
            !r.Restock || !ValidAutomaticOrder(r,db,stock) || r.Before!=r.ExpectedHeld ||
            Funds(r.Currency)!=r.Funds || RestockBlocked() || !RestockPage(r.Shop,out var series,out int sub))return false;
        addon=gui.GetAddonByName<AddonInclusionShop>("InclusionShop");
        if(addon==null || !addon->IsReady || !addon->IsVisible || addon->AtkValues==null ||
            addon->AtkValuesCount<299 || !restockMenus.Ready(r.Id,addon->Id,now))return false;
        var menu=AgentInclusionShop.Instance();
        if(menu==null || !menu->IsAgentActive() || !menu->IsAddonShown() || menu->AddonId!=addon->Id ||
            menu->Data==null || !ActiveVendor(1013397,ScripDesk,3539066))return false;
        var d=menu->Data;
        if(!d->IsShopReady || d->NeedsAddonRefresh || d->InclusionShopId!=ScripDesk ||
            d->CategoryCount is <1 or >30)return false;
        int page=-1;
        for(int i=0;i<d->CategoryCount;i++)
        {
            int mapped=d->CategoryIndexMap[i];
            if(mapped>=d->Categories.Length)return false;
            if(d->Categories[mapped].InclusionShopSeriesId!=series)continue;
            if(page>=0)return false;
            page=i;
        }
        if(page<0)return false;
        if(d->SelectedCategoryIndex!=page)
        {
            if(navigate && restockMenus.Move(true,now))RestockMenu(addon,12,page);
            return false;
        }
        ref var cat=ref d->Categories[d->CategoryIndexMap[page]];
        if(cat.SubCategories==null || sub>=cat.SubCategoryCount || cat.SubCategoryCount>60 ||
            d->VisibleSubCategoryCount is <2 or >60)return false;
        int tab=-1;
        // Tab zero is the placeholder, even when the first visible subrow is zero.
        for(int i=1;i<d->VisibleSubCategoryCount;i++)
            if(d->SubCategoryIndexMap[i]==sub)
            {
                if(tab>=0)return false;
                tab=i;
            }
        if(tab<0)return false;
        if(d->SelectedSubCategoryTab!=tab)
        {
            if(navigate && restockMenus.Move(false,now))RestockMenu(addon,13,tab);
            return false;
        }
        if(d->SelectedSubCategoryIndex!=sub)return false;
        ref var list=ref cat.SubCategories[sub];
        var rows=addon->TypedAtkValues;
        int count=Number(rows->ItemCount);
        if(count is <1 or >60 || addon->AtkValuesCount<299+18*count || list.ItemCount is <1 or >60)return false;
        for(int i=0;i<count;i++)
        {
            ref var row=ref rows->Items[i];
            if(Number(row.ItemId)!=r.Item)continue;
            int mapped=d->ItemIndexMap[i];
            if(index>=0 || mapped>=list.ItemCount)return false;
            ref var offer=ref list.Items[mapped];
            var line=new RestockLine(offer.GiveItemId[0],(int)offer.GiveAmount[0],Number(row.GiveCount),
                Number(row.GiveItemId[0]),Number(row.GiveAmount[0]),Number(row.MaxAmount));
            if(!line.Matches(r) || offer.GiveItemHq[0]!=0 || offer.GiveAmount[1]!=0 ||
                offer.CostAmount[0]!=line.Cost || offer.CostAmount[1]!=0 || offer.CostAmount[2]!=0)return false;
            uint currency=offer.CostItemId[0];
            if(offer.CostType[0]==3)
            {
                var manager=CurrencyManager.Instance();
                if(manager==null || currency>byte.MaxValue)return false;
                currency=manager->GetItemIdBySpecialId((byte)currency);
            }
            else if(offer.CostType[0]!=0)return false;
            if(currency!=r.Currency)return false;
            index=i;
        }
        return index>=0;
    }

    private unsafe bool SelectRestock(Receipt r,long now)
    {
        pendingInfo="Checking the selected reward, unlocked shop tab and scrip price.";
        return !r.Issued && r.Status=="Accepted" && gui!=null && !gui.GetAddonByName("ShopExchangeItemDialog").IsVisible &&
            RestockRow(r,true,now,out _,out _);
    }

    private unsafe bool RestockVendor(Receipt r,bool submit)
    {
        long now=Environment.TickCount64;
        if(r.Issued!=submit || r.Status!=(submit?"Purchasing":"Accepted") || gui==null ||
            gui.GetAddonByName("ShopExchangeItemDialog").IsVisible ||
            !RestockRow(r,false,now,out var addon,out int index))return false;
        if(!submit)return true;
        if(r.Territory!=156 || !AuthorizedDelivery(r))return false;
        restockPrompt=null;
        ushort shopId=addon->Id;
        var existing=gui.GetAddonByName<AddonShopExchangeItemDialog>("ShopExchangeItemDialog");
        ushort previous=existing==null ? (ushort)0 : existing->Id;
        AtkValue* args=stackalloc AtkValue[3];
        args[0]=new(){Type=AtkValueType.Int,Int=14};
        args[1]=new(){Type=AtkValueType.UInt,UInt=(uint)index};
        args[2]=new(){Type=AtkValueType.UInt,UInt=(uint)r.Requested};
        addon->FireCallback(3,args,true);
        // Bind only a new confirmation created synchronously by this exact
        // callback. A later, unrelated prompt can never inherit this authority.
        var dialog=gui.GetAddonByName<AddonShopExchangeItemDialog>("ShopExchangeItemDialog");
        if(dialog!=null && dialog->Id!=0 && dialog->Id!=previous && (dialog->ParentId==shopId || dialog->HostId==shopId ||
            dialog->BlockedParentId==shopId))
            restockPrompt=(r.Id,shopId,index,dialog->Id,now+5000);
        return true;
    }

    private unsafe void CheckRestockPrompt(Receipt r,long now)
    {
        if(gui==null || !r.Issued || r.Status!="Purchasing" || !r.Restock)return;
        var dialog=gui.GetAddonByName<AddonShopExchangeItemDialog>("ShopExchangeItemDialog");
        if(restockPrompt is not {} request || request.Id!=r.Id || now>request.Expires ||
            RestockBlocked() || dialog==null || dialog->Id!=request.Dialog)
        {
            restockPrompt=null;
            pendingInfo="Waiting for the purchase. Review any unverified game prompt yourself.";
            return;
        }
        if(!dialog->IsReady || !dialog->IsVisible || !dialog->IsFullyLoaded())return;
        restockPrompt=null;
        pendingInfo="Verify the game dialog before confirming.";
        if(dialog->ParentId!=request.Shop && dialog->HostId!=request.Shop && dialog->BlockedParentId!=request.Shop ||
            !RestockRow(r,false,now,out var shop,out int index) || shop->Id!=request.Shop || index!=request.Row)return;
        var d=AgentInclusionShop.Instance()->Data;
        if(d->SelectedItemIndex!=index || d->SelectedCurrencyCount>1 ||
            d->SelectedCurrencyCount==1 && d->SelectedCurrencies[0].ItemId!=r.Currency)return;
        var button=dialog->ExchangeButton;
        if(button==null || !button->IsEnabled || dialog->CancelButton==null ||
            dialog->UldManager.NodeList==null || dialog->UldManager.NodeListCount is 0 or >256)return;
        // Never accept a changed quantity or a generic Yes/No dialog.
        for(int i=0;i<dialog->UldManager.NodeListCount;i++)
        {
            var node=dialog->UldManager.NodeList[i];
            if(node==null || !node->IsVisible())continue;
            var input=node->GetAsAtkComponentNumericInput();
            if(input!=null && input->Value!=r.Requested)return;
        }
        AtkValue confirm=new(){Type=AtkValueType.Int,Int=0};
        dialog->FireCallback(1,&confirm,true);
        pendingInfo="Verifying reward and scrip balance.";
    }
}
