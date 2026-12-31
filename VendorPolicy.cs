using System.Numerics;

namespace SentinelExchange;

internal readonly record struct Source(Offer Offer,Seller Seller,int? Affordable,int? Fare,float Distance,int Shared)
{
    public bool Seasonal => Offer.Gate.Contains("Seasonal event",StringComparison.Ordinal);
    public bool Local => float.IsFinite(Distance);
    public double Cost => Offer.Simple && Offer.Prices[0].Item==1
        ? (double)Offer.Prices[0].Cost/Offer.Yield+(Fare??0) : double.PositiveInfinity;
}

internal static class VendorPolicy
{
    internal static bool Supported(Catalog db,Offer o,Seller n) => o is {Gil:true,Simple:true,Yield:1,Gate.Length:0} &&
        o.Prices[0].Item==1 && o.Item!=1 && n.Fixed &&
        db.Entrances.GetValueOrDefault((n.Npc,o.Shop))!=0 &&
        db.Goods.GetValueOrDefault(o.Item) is {Stack:>1,Unique:false,Action:0};

    internal static int? Affordable(Offer o,Snapshot stock)
    {
        if(!stock.Ready || o.Prices.Length==0 || o.Yield<1)return null;
        long count=int.MaxValue;
        foreach(var p in o.Prices)
        {
            if(p.Item==0 || p.Cost<=0 || p.Rating!=0 || !p.Hq&&!stock.Wallet.ContainsKey(p.Item))return null;
            int held=p.Hq?stock.Hq.GetValueOrDefault(p.Item):stock.Wallet[p.Item];
            count=Math.Min(count,held/p.Cost);
        }
        return (int)Math.Min(int.MaxValue,count*o.Yield);
    }

    private static (uint,uint,uint,Vector3) Stop(Seller n)=>(n.Npc,n.Territory,n.Map,n.World);

    internal static IEnumerable<Source> Rank(Catalog db,Snapshot stock,IEnumerable<Offer> offers,uint territory,Vector3? player,
        IReadOnlyDictionary<uint,int> fares, IEnumerable<Offer> list)
    {
        // Count the selected offers at this physical counter, never another shop
        // selling the same item for a different currency or another copy of the NPC.
        var other=new Dictionary<(uint,uint,uint,Vector3),int>();
        foreach(var item in list.Where(o=>o.Simple && o.Gate.Length==0 && Affordable(o,stock)>0).GroupBy(o=>o.Item))
        foreach(var stop in item.SelectMany(o=>db.Sellers.GetValueOrDefault(o.Shop)??[]).Where(n=>n.Fixed).Select(Stop).Distinct())
            other[stop]=other.GetValueOrDefault(stop)+1;
        IEnumerable<Source> All()
        {
            foreach(var o in offers)
            {
                var affordable=Affordable(o,stock);
                if(!db.Sellers.TryGetValue(o.Shop,out var sellers) || sellers.Count==0)
                {
                    yield return new(o,new(0,"Seller unknown"),affordable,null,float.PositiveInfinity,0);
                    continue;
                }
                foreach(var n in sellers)
                {
                    bool here=n.Fixed&&territory==n.Territory;
                    int? fare=here?0:n.Teleport!=0 && fares.TryGetValue(n.Teleport,out var gil) && gil>=0?gil:null;
                    var distance=here&&player.HasValue?Vector3.Distance(player.Value,n.World):float.PositiveInfinity;
                    yield return new(o,n,affordable,fare,float.IsFinite(distance)?distance:float.PositiveInfinity,other.GetValueOrDefault(Stop(n)));
                }
            }
        }
        return All().DistinctBy(x=>(x.Offer.Key,Stop(x.Seller)))
            .OrderBy(x=>!x.Seller.Fixed).ThenBy(x=>x.Affordable is not >0)
            .ThenBy(x=>x.Seasonal).ThenBy(x=>x.Offer.Gate.Length!=0)
            .ThenBy(x=>x.Seller.Territory!=territory).ThenBy(x=>x.Fare==null)
            .ThenByDescending(x=>x.Shared).ThenBy(x=>x.Cost).ThenBy(x=>x.Distance)
            .ThenBy(x=>x.Seller.Npc);
    }
}

internal sealed partial class Feature
{
    private IEnumerable<Source> Rank(IEnumerable<Offer> offers) =>
        VendorPolicy.Rank(db,stock,offers,client?.TerritoryType??0,objects?.LocalPlayer?.Position,fares,
            Book?.Current.Lines.Where(l=>l.Enabled && db.ByKey.TryGetValue(l.Offer,out var o) &&
                l.Left(stock.Held(o.Item))>0 && (!l.SkipOwned || Ownership(o.Item)!=true))
                .Select(l=>db.ByKey[l.Offer])??[]);

    // Read only. Vendor prices never grant a Workshop order or transaction.
    private string VendorRows(Request q)
    {
        if(q.Item==0 && q.Npc==0)return Failure("Specify an item or vendor.");
        IEnumerable<Offer> offers=q.Item!=0?db.ByItem.GetValueOrDefault(q.Item)??[]:db.Offers;
        var all=Rank(offers.Where(o=>(q.Currency==0 || o.Simple && o.Prices[0].Item==q.Currency)
            && (q.Shop==0||q.Shop==o.Shop)))
            .Where(x=>(q.Territory==0||q.Territory==x.Seller.Territory) && (q.Npc==0||q.Npc==x.Seller.Npc))
            .OrderByDescending(x=>VendorPolicy.Supported(db,x.Offer,x.Seller)).ToArray();
        var rows=all.Skip(q.Offset).Take(128).Select(x=>
        {
            var o=x.Offer;
            var n=x.Seller;
            var currency=o.Simple?o.Prices[0].Item:0;
            return new {o.Item,Name=db.Name(o.Item),o.Shop,o.Store,Menu=db.Menus.GetValueOrDefault(o.Shop),o.Gate,
                Vendor=n.Name,n.Territory,n.Zone,n.Npc,n.Map,n.Region,n.Housing,
                n.World.X,n.World.Y,n.World.Z,MapX=n.X,MapY=n.Y,n.Teleport,n.Travel,x.Fare,
                Currency=currency,Cost=o.Simple?o.Prices[0].Cost:0,o.Prices,o.Yield,o.Hq,o.Bundle,
                Held=stock.Ready?stock.Held(o.Item):-1,Balance=Funds(currency),x.Affordable,
                AutoBuy=VendorPolicy.Supported(db,o,n)};
        }).ToArray();
        return Json(new{Status="Completed",Message="",Total=all.Length,Rows=rows});
    }

    private string RequestMaterial(Journal j,Request q,Guid id)
    {
        var r=new Receipt{Id=id,At=Clock(),Item=q.Item,Currency=q.Currency,Shop=q.Shop,Npc=q.Npc,
            ExpectedHeld=q.ExpectedHeld,Workshop=true,Material=true,Requested=q.Quantity,
            Limit=q.Limit,Reserve=q.Reserve,Territory=q.Territory,MinRating=q.MinRating,
            Message="Opening Workshop’s approved material vendor."};
        var choices=db.ByItem.GetValueOrDefault(q.Item)?.Where(o=>o.Shop==q.Shop&&o.Gil).Take(2).ToArray();
        if(choices is not [var offer] || !offer.Simple || q.Cost!=offer.Prices[0].Cost || q.Yield!=offer.Yield ||
            q.Yield!=1 || (long)q.Cost*q.Quantity!=q.Limit)
        {
            r.Halt("No unique vendor at the approved price.","VendorUnavailable");
            return Json(r);
        }
        r.Offer=offer.Key;
        if(inFlight!=null || auto || !AuthorizedDelivery(r))
        {
            r.Halt("Check current Workshop authorization, travel handoff, bags and activity.");
            return Json(r);
        }
        Begin(j,r);
        if(r.Pending)
        {
            materialSession=new(id);
            tickAt=0;
            deadline=Environment.TickCount64+20000;
        }
        return Json(r);
    }

    private void TryReconcile(Journal j,Receipt r)
    {
        if(!r.Review || !r.Material || inFlight!=null || j.History.Values.Any(x=>x.Id!=r.Id&&
           x.At>=r.At && x.Currency==r.Currency && x.Issued))return;
        if(framework!=null)
        {
            if(!Ready || !loaded)return;
            stock=Capture();
        }
        if(stock.Ready && Funds(r.Currency) is int balance && r.Reconcile(stock.Held(r.Item),balance,Clock()))
        {
            RecordReceipt(r);
            Commit();
        }
    }
}
