namespace SentinelExchange;

// Automatic actions belong to one live Workshop ticket. The read-only probes,
// original turnin/buy calls and ordinary shopping lists grant no such permission.
internal sealed partial class Feature
{
    private string DeliveryInfo(uint item)
    {
        var rows=db.Appraisals.Where(a=>a.Item==item && a.Shop==3866626 && db.Scrips.Contains(a.Currency)).Take(2).ToArray();
        if(rows is not [var route] || route.Low<1 || route.First<1)
            return Failure("No unique Revenant’s Toll appraisal for this item.");
        if(Funds(route.Currency) is not int funds || Cap(route.Currency) is not >0)
            return Failure("Cannot confirm the scrip wallet and cap.");
        return Json(new {Status="Completed",Message="",Item=item,route.Currency,route.Shop,Balance=funds,Cap=Cap(route.Currency),
            Npc=1013396,Rows=new[]{new{route.Item,Name=db.Name(item),route.Currency,route.Shop,route.Low,route.Mid,
                route.High,route.First,route.Second,route.Third}}});
    }

    internal static bool ValidAutomaticOrder(Receipt r,Catalog db,Snapshot stock)
    {
        if(!stock.Ready || !r.Workshop || r.Id==Guid.Empty || r.Item==0 || r.Currency==0 || r.Shop==0 ||
            r.Requested is <1 or >99 || r.ExpectedHeld<0 || r.ExpectedHeld!=stock.Held(r.Item) ||
            r.Material && r.TurnIn)return false;
        if(r.Material)return r.Currency==1 && r.MinRating==0 && r.Reserve>=0 && r.Limit>0 &&
            db.ByKey.TryGetValue(r.Offer,out var line) && line.Item==r.Item && line.Shop==r.Shop &&
            line.Simple && (long)line.Prices[0].Cost*r.Requested==r.Limit &&
            db.Sellers.TryGetValue(r.Shop,out var places) &&
            places.Any(n=>n.Npc==r.Npc && n.Territory==r.Territory && VendorPolicy.Supported(db,line,n));
        if(!db.Scrips.Contains(r.Currency))return false;
        if(r.Delivery)
            return r.Npc==1013396 && r.Shop==3866626 && r.Requested==1 && r.ExpectedHeld>0 &&
                r.Limit==0 && r.Reserve==0 && r.MinRating>0 &&
                db.Appraisals.Count(a=>a.Item==r.Item && a.Shop==r.Shop && a.Currency==r.Currency && r.MinRating>=a.Low)==1;
        return r.Restock && r.Npc==1013397 && r.MinRating==0 && r.Reserve>=0 && r.Limit>0 &&
            db.ByKey.TryGetValue(r.Offer,out var o) && o.Item==r.Item && o.Shop==r.Shop && SupportsRestock(db,o) &&
            r.Currency==o.Prices[0].Item && (long)o.Prices[0].Cost*r.Requested==r.Limit;
    }

    // Workshop verifies the desk and relinquishes its travel lease before
    // Exchange accepts a ticket. Do not acquire navigation or move the player.
    internal static bool TravelReleased() => SentinelCore.Navigation.MtrLease.Owner.Length==0;

    private bool AuthorizedDelivery(Receipt r)
    {
        if(!CanStart || client?.TerritoryType!=(r.Material?r.Territory:156u) || framework?.IsInFrameworkUpdateThread!=true ||
            !TravelReleased() || !ValidAutomaticOrder(r,db,stock))return false;
        try
        {
            var gate=pi!.GetIpcSubscriber<string,bool>("Sentinel.SentinelWorkshop.ApproveExchange.v1");
            return gate.HasFunction && gate.InvokeFunc(Json(new {r.Id,r.Item,r.Currency,r.Shop,r.Npc,
                r.TurnIn,r.ExpectedHeld,Quantity=r.Requested,r.MinRating,r.Reserve,r.Limit}));
        }
        catch { return false; }
    }

    private void ProcessDelivery(Journal j, Receipt r,long now)
    {
        try
        {
            if(!lease.TryAcquire())
            { pendingInfo="Waiting for exclusive activity control.";return; }
            stock=Capture();
            if(!AuthorizedDelivery(r)) { r.Halt("Order, shop or inventory changed.");FinishReceipt(r);return; }
            if(Policy.Check(r,db,stock,j,Ownership(r.Item)) is {} error)
            { r.Halt(error,StatusOf(error));FinishReceipt(r);return; }
            if(r.Delivery && !Policy.CanSubmitAppraisal(r,db,stock))
            { r.Halt("Check collectability, item count and scrip capacity.");FinishReceipt(r);return; }
            if(r.Material)
            {
                if(OpenMaterial(r,now))Submit(r,true);
                return;
            }
            if(r.Delivery ? SelectAppraisal(r,now) : SelectRestock(r,now)) Submit(r,true);
        }
        catch
        {
            if(inFlight==r)
            { r.Halt("Appraiser or shop unavailable. Check inventory and wallet.");FinishReceipt(r); }
        }
    }
}
