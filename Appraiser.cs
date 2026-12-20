using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace SentinelExchange;

// Native callback 12 counts item rows, including collapsed groups' children.
// The visible renderer index and the row number in the sheet are different.
internal struct AppraisalRows(string label)
{
    private int count, matches, position;
    private bool confirmed, disabled;
    internal static bool Header(uint flags) => (flags & 0xF) is
        (uint)TreeListItemType.Group or (uint)TreeListItemType.SectionHeader;
    internal void Observe(string text,bool selected,bool unavailable)
    {
        if(!string.IsNullOrWhiteSpace(label) && string.Equals(text,label,StringComparison.Ordinal))
        {
            matches++;
            position=count;
            confirmed=selected;
            disabled=unavailable;
        }
        count++;
    }
    internal bool Usable => count>0 && matches<=1 && !disabled;
    internal int Index => matches==1 && !disabled ? position : -1;
    internal bool Selected => Index>=0 && confirmed;
}

internal enum Pick { Wait, Category, Item, Verified }

internal sealed class AppraisalSelection
{
    private Guid ticket;
    private long next;
    private bool categorySent,itemSent;

    // One category change and one row change at most. A callback never counts
    // as selection confirmation. The owning receipt has a separate deadline.
    internal Pick Advance(Guid id,long now,AppraisalRows rows)
    {
        if(id==Guid.Empty || !rows.Usable)return Pick.Wait;
        if(ticket!=id)
        {
            ticket=id;
            next=0;
            categorySent=itemSent=false;
        }
        if(now<next)return Pick.Wait;
        if(rows.Selected)return Pick.Verified;
        if(itemSent)return Pick.Wait;
        if(rows.Index>=0)
        {
            itemSent=true;
            next=now+500;
            return Pick.Item;
        }
        if(categorySent)return Pick.Wait;
        categorySent=true;
        next=now+500;
        return Pick.Category;
    }
}

internal sealed partial class Feature
{
    private readonly AppraisalSelection selection=new();
    private (uint Shop,uint Item,int Category)? appraisalTab;

    private unsafe bool MatchingAppraiser(Receipt r)
    {
        var events=EventFramework.Instance();
        if(events==null || r.Shop==0)return false;
        if(r.Delivery && r.Npc==1013396 && r.Shop==3866626)
            return ActiveVendor(1013396,3866626,721585);
        var shop=events->GetEventHandlerById(r.Shop);
        if(shop!=null && shop->EventGameObject!=null)
            return shop->GetEventId().Id==r.Shop && (r.Npc==0 || shop->EventGameObject->BaseId==r.Npc);

        // Rowena's appraiser can keep the enclosing CustomTalk event active.
        // Require both links in the live sheets as well as this exact NPC.
        if(!r.Delivery || data==null || !data.GetExcelSheet<ENpcBase>().TryGetRow(r.Npc,out var seller))return false;
        var talks=data.GetExcelSheet<CustomTalk>();
        foreach(var entry in seller.ENpcData)
        {
            if(entry.RowId==0 || !talks.TryGetRow(entry.RowId,out var talk) || talk.SpecialLinks.RowId!=r.Shop)continue;
            var handler=events->GetEventHandlerById(entry.RowId);
            if(handler!=null && handler->GetEventId().Id==entry.RowId && handler->EventGameObject!=null &&
                handler->EventGameObject->BaseId==r.Npc)return true;
        }
        return false;
    }

    private int AppraisalCategory(Receipt r)
    {
        if(appraisalTab is {} last && last.Shop==r.Shop && last.Item==r.Item)return last.Category;
        if(data==null || !data.GetExcelSheet<CollectablesShop>().TryGetRow(r.Shop,out var shop) ||
            shop.RewardType!=1 || !db.Goods.TryGetValue(r.Item,out var target))return -1;
        var label=target.Name.Trim();
        if(label.Length==0 || db.Appraisals.Any(a=>a.Shop==r.Shop && a.Item!=r.Item &&
            string.Equals(db.Name(a.Item).Trim(),label,StringComparison.Ordinal)))return -1;
        int index=-1,category=-1;
        foreach(var group in shop.ShopItems)
        {
            ++index;
            if(group.RowId==0 || group.ValueNullable is not {} rows)continue;
            foreach(var row in rows)
            {
                if(row.Item.RowId!=r.Item)continue;
                if(category!=-1 || index>10)return -1;
                category=index;
            }
        }
        if(category>=0)appraisalTab=(r.Shop,r.Item,category);
        return category;
    }

    private static unsafe void AppraisalCallback(AtkUnitBase* window,int operation,uint value,bool update=false)
    {
        AtkValue* args=stackalloc AtkValue[2];
        args[0]=new(){Type=AtkValueType.Int,Int=operation};
        args[1]=new(){Type=AtkValueType.UInt,UInt=value};
        window->FireCallback(2,args,update);
    }

    private unsafe bool SelectAppraisal(Receipt r,long now)
    {
        if(!r.Delivery || r!=inFlight || r.Status!="Accepted" || r.Issued || !lease.IsHeld)return false;
        var window=AppraisalWindow(r);
        if(window==null)
        {pendingInfo="Waiting for the approved appraiser and eligible inventory.";return false;}
        int category=AppraisalCategory(r);
        if(category<0)
        {pendingInfo="Cannot identify one matching appraisal category.";return false;}
        var rows=ReadAppraisalRows(window,db.Name(r.Item));
        switch(selection.Advance(r.Id,now,rows))
        {
            case Pick.Category:
                pendingInfo="Selecting the appraisal category.";
                AppraisalCallback(window,14,(uint)category);
                break;
            case Pick.Item:
                pendingInfo="Selecting "+db.Name(r.Item);
                AppraisalCallback(window,12,(uint)rows.Index);
                break;
            case Pick.Verified:
                return true;
            default:
                pendingInfo="Waiting for the exact enabled appraisal row.";
                break;
        }
        return false;
    }
}
