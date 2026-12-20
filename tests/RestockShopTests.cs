namespace SentinelExchange;

internal static class RestockShopTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string what)
        {
            if(!ok)throw new InvalidOperationException("Workshop shop · "+what);
            ++checks;
        }
        const uint scrip=33913,item=910,shop=1769200;
        var good=new Good(item,"Test material",Stack:999);
        var offer=new Offer(item,1,shop,"Test store",[new(scrip,25)]);
        var catalog=new Catalog{Scrips=[scrip],Offers=[offer]};
        catalog.Goods[item]=good;
        catalog.Index();
        bool Allowed(Offer o)=>Feature.SupportsRestock(catalog,o);
        Check(!Allowed(offer),"no implicit vendor");
        catalog.Inclusion[shop]=[3801093];
        Check(!Allowed(offer),"exclude other shops");
        catalog.Inclusion[shop].Add(3801094);
        Check(Allowed(offer),"single stackable reward");
        Check(!Allowed(offer with {Prices=[new(1,25)]}) && !Allowed(offer with {Gil=true}) &&
            !Allowed(offer with {Prices=[new(scrip,0)]}),"exclude non-scrip and invalid payments");
        Check(!Allowed(offer with {Prices=[new(scrip,25),new(1,1)]}) && !Allowed(offer with {Yield=2}) &&
            !Allowed(offer with {Bundle=true}) && !Allowed(offer with {Hq=true}),"exclude complex offers");
        foreach(var unsupported in new[]{good with {Stack=1},good with {Unique=true},good with {Action=1}})
        {
            catalog.Goods[item]=unsupported;
            Check(!Allowed(offer),"exclude equipment, unique items and unlocks");
        }
        catalog.Goods[item]=good;
        var stock=new Snapshot{Ready=true,Free=1};
        stock.Bags[item]=12;
        stock.Wallet[scrip]=1200;
        stock.Slack[item]=99;
        var r=new Receipt{Id=Guid.NewGuid(),Workshop=true,Npc=1013397,Item=item,Currency=scrip,Shop=shop,
            Offer=offer.Key,ExpectedHeld=12,Requested=40,Limit=1000,Reserve=200};
        var journal=new Journal();
        bool Authorized()=>Feature.ValidAutomaticOrder(r,catalog,stock);
        Check(Authorized() && Policy.Check(r,catalog,stock,journal,null)==null,"exact order that fits existing stack");
        r.Npc=1013396;
        Check(!Authorized(),"appraiser cannot sell");
        r.Npc=1013397;
        r.Workshop=false;
        Check(!Authorized(),"manual purchase is never automatic");
        r.Workshop=true;
        r.ExpectedHeld++;
        Check(!Authorized(),"bag drift before selection");
        r.ExpectedHeld--;
        r.Limit++;
        Check(!Authorized(),"no rounding up the approval");
        r.Limit--;
        var row=new RestockLine(item,1,1,(int)scrip,25,40);
        Check(row.Matches(r),"exact amount available at the live price");
        Check(!(row with {Item=item+1}).Matches(r) && !(row with {Currency=1}).Matches(r) &&
            !(row with {Prices=2}).Matches(r) && !(row with {Yield=3}).Matches(r),"wrong item or tender");
        Check(!(row with {Cost=26}).Matches(r) && !(row with {Cost=24}).Matches(r) &&
            !(row with {Cost=int.MaxValue}).Matches(r) && !(row with {Maximum=39}).Matches(r),"never substitute a quote or quantity");
        r.Reserve++;
        Check(!row.Matches(r),"protect saved scrip reserve");
        r.Reserve--;
        r.Requested=100;
        Check(!Authorized(),"native maximum quantity");
        r.Requested=40;
        var menu=new RestockSelection();
        Check(!menu.Ready(Guid.Empty,3,0) && !menu.Ready(r.Id,0,0),"valid ticket and shop window");
        Check(menu.Ready(r.Id,3,0) && menu.Move(true,0) && !menu.Ready(r.Id,3,499),"allow category time to settle");
        Check(menu.Ready(r.Id,3,500) && !menu.Move(true,500) && menu.Move(false,500),"one category and one subtab");
        Check(!menu.Ready(r.Id,4,1100) && !menu.Move(false,1100) && !menu.Move(true,1100),"no callback replay or window replacement");
        Check(menu.Ready(Guid.NewGuid(),4,1200) && menu.Move(false,1200),"new ticket may start on selected category");
        r.Status="Purchasing";
        r.Issued=true;
        Check(!r.Observe(52,1200,null) && !r.Observe(12,200,null),"one inventory delta is insufficient");
        Check(r.Observe(52,200,null) && r.Status=="Completed" && r.Spent==1000 &&
            !r.Observe(52,200,null),"confirmed payment and receipt exactly once");
        Console.WriteLine($"PASS {checks} Workshop shop checks");
    }
}
