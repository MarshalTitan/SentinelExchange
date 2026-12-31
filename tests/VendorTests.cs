using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SentinelExchange;

internal static class VendorTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool condition,string what)
        {
            if(!condition)throw new InvalidOperationException("Vendor test · "+what);
            ++count;
        }
        using var f=Demo.Create(new());
        var db=f.db;
        var j=f.Book!;
        var stock=f.stock;
        var good=db.ByItem[901][0];
        var seller=new Seller(101,"Quartermaster","Town",33,44,25,28,new Vector3(101,102,103),"Plaza","Base",55);
        var nearby=seller with {Npc=102,World=new Vector3(100,100,100)};
        db.Sellers[3]=[seller,seller,nearby,seller with {Npc=103,World=default},new(104,"House",Housing:true)];
        db.Entrances[(101,3)]=3;
        db.Entrances[(102,3)]=4;
        var quoted=VendorPolicy.Rank(db,stock,[good],33,nearby.World,new Dictionary<uint,int>(),[good]).ToArray();
        Check(quoted.Length==4 && quoted[0].Seller==nearby && quoted[0].Fare==0 && quoted[0].Shared==1,"one distinct location per offer and local distance");
        Check(quoted.Count(x=>VendorPolicy.Supported(db,x.Offer,x.Seller))==2,"no automation from housing or unknown coordinates");
        var remote=seller with {Territory=51};
        var extra=good with {Shop=25,Item=904};
        db.Sellers[3].Add(remote);
        db.Sellers[25]=[remote,remote];
        var stops=VendorPolicy.Rank(db,stock,[good],33,nearby.World,new Dictionary<uint,int>{{55,3}},
            [good,extra,extra,extra with {Gate="Seasonal event",Item=910},extra with {Prices=[new(1,int.MaxValue)],Item=911}]).ToArray();
        Check(stops[0].Seller==nearby && stops[0].Shared==1 && stops.Single(x=>x.Seller==remote).Shared==2,
            "local first, no merged NPC across zones, duplicate, gated or unaffordable lines");
        db.Sellers[25].Add(seller);
        Check(VendorPolicy.Rank(db,stock,[good],33,nearby.World,new Dictionary<uint,int>(),[good,extra]).First().Seller==seller,
            "prefer a compatible combined local stop");
        db.Sellers[3].Remove(remote);
        db.Sellers.Remove(25);
        var confirm=new FareApproval(seller,8,9,70,8000);
        Check(confirm.Matches(seller,8,9,70,8000) && !confirm.Matches(nearby,8,9,70,7100) &&
            !confirm.Matches(seller,8,9,71,7100) && !confirm.Matches(seller,8,9,70,8001) &&
            !confirm.Matches(seller,8,19,70,7100) && !confirm.Matches(seller,18,9,70,7100),
            "confirm exact counter, zone, world, quote and deadline");
        using(var visit=new VendorTravel())
        using(var activity=new SentinelCore.SentinelActivityLease("SentinelWorkshop"))
        using(var path=new SentinelCore.Navigation.MtrLease("SentinelWorkshop",15))
        {
            int calls=0;
            bool Send(){calls++;return true;}
            Check(activity.TryAcquire() && !visit.TryStart(33,0,Send) && activity.IsHeld && Feature.TravelReleased(),
                "busy activity prevents travel");
            activity.Release();
            Check(path.Acquire() && !visit.TryStart(33,0,Send) && path.Held && calls==0 && SentinelCore.SentinelActivityLease.CurrentOwner=="",
                "busy path prevents travel without leaking activity");
            path.Release();
            Check(!visit.TryStart(33,0,()=>false) && Feature.TravelReleased() && !visit.Active,"refused dispatch releases");
            try{visit.TryStart(33,0,()=>throw new IOException());}catch(IOException){}
            Check(!visit.Active && Feature.TravelReleased() && SentinelCore.SentinelActivityLease.CurrentOwner=="","failed dispatch releases both leases");
            Check(visit.TryStart(33,0,Send) && !visit.TryStart(33,100,Send) && calls==1 && !Feature.TravelReleased(),
                "one teleport while awaiting arrival");
            Check(visit.Status(20) is {Plugin:"SentinelExchange",Mode:"External",Motion:"Teleporting",Busy:true,
                Owns:true,Destination:"",Territory:20} && visit.Status(0)==null,
                "report a supervised external teleport to Hub without destination details");
            visit.Update(400,20,true);visit.Update(900,33,false);
            Check(visit.Active && !activity.TryAcquire(),"hold through loading and destination transition");
            Check(!visit.Update(1400,33,true) && !visit.Active && visit.Status(33)==null && Feature.TravelReleased() && SentinelCore.SentinelActivityLease.CurrentOwner=="",
                "release promptly on observed arrival");
            Check(visit.TryStart(33,0,Send) && visit.Update(45000,20,false) && calls==2 && !visit.Active && Feature.TravelReleased(),
                "uncertain trip times out without replay");
        }
        Check(!VendorPolicy.Supported(db,good with {Gate="Seasonal event"},seller) &&
            !VendorPolicy.Supported(db,good with {Yield=2},seller) &&
            !VendorPolicy.Supported(db,good with {Hq=true},seller) &&
            !VendorPolicy.Supported(db,good with {Prices=[new(1,2),new(800,1)]},seller) &&
            !VendorPolicy.Supported(db,good with {Gil=false},seller),"no seasonal, HQ, bundle, barter or special shop automation");
        Check(VendorPolicy.Affordable(db.ByItem[907][0],stock)==3,"mixed currency limiting tender");
        Check(Feature.ItemId(1000901)==901 && Feature.ItemId(500901)==901 && Feature.ItemId(901)==901 && Feature.ItemId(1000000)==0 &&
            Feature.ItemId(ulong.MaxValue)==0,"normalize native item IDs");
        JObject Ask(object q)=>JObject.Parse(f.Handle(JsonConvert.SerializeObject(q)));
        int initial=j.History.Count;
        var response=Ask(new{Op="vendors",Item=901,Currency=1});
        var row=response["Rows"]![0]!;
        Check((int?)response["Total"]==4 && (bool?)row["AutoBuy"]==true && (uint?)row["Teleport"]==55 &&
            (float?)row["Y"]==102 && (float?)row["MapY"]==28 && (int?)row["Held"]==12 &&
            (int?)row["Balance"]==stock.Wallet[1] && (int?)row["Cost"]==10,"shop quote includes world and map coordinates, bags, price and gil");
        Check((int?)Ask(new{Op="vendors",Npc=101})["Total"]==1 && f.inFlight==null && j.History.Count==initial,"reverse lookup cannot dispatch");
        var r=new Receipt{Id=Guid.NewGuid(),Workshop=true,Material=true,Offer=good.Key,Shop=3,Npc=101,Territory=33,
            Item=901,Currency=1,ExpectedHeld=12,Requested=40,Limit=400,Reserve=500,At=f.Clock()};
        string? Validate()=>Policy.Check(r,db,stock,j,null);
        Check(Validate()==null && r.Expected==400,"matching route, quote and inventory");
        r.ExpectedHeld++;
        Check(Validate()!=null,"changed stock");
        r.ExpectedHeld--;r.Limit++;
        Check(Validate()!=null,"changed price");
        r.Limit--;r.Territory++;
        Check(Validate()!=null,"wrong destination");
        r.Territory--;r.Npc=103;
        Check(Validate()!=null,"missing route");
        r.Npc=101;
        int initialGil=stock.Wallet[1];
        stock.Wallet[1]=899;
        Check(Validate()=="InsufficientCurrency","minimum wallet");
        stock.Wallet[1]=initialGil;
        stock.Free=0;
        Check(Validate()=="InventoryFull","insufficient slots");
        stock.Free=9;
        j.Budgets[1]=new Budget{Limit=400,Spent=1};
        Check(Validate()!=null,"remaining payment budget");
        j.Budgets[1].Limit=1000;
        var request=new{Op="material",r.Id,r.Item,r.Shop,r.Npc,r.Currency,r.Territory,r.Limit,r.Reserve,r.ExpectedHeld,Quantity=40,Cost=10,Yield=1};
        Check((string?)Ask(request)["Status"]=="Failed" && f.inFlight==null && j.History.Count==initial,"no live Workshop authorization");
        Check((string?)Ask(request with {Cost=11})["Status"]=="VendorUnavailable","price change refused before interaction");
        Check(Validate()==null,"final actual quote");
        r.Status="Purchasing";r.Issued=true;
        j.History.Add(r.Id,r);
        var settings=new Settings();
        var journal=settings.Open(1);
        journal.History.Add(r.Id,r);
        journal.Budgets[1]=new Budget{Limit=1000};
        using var restart=new Feature(JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(settings))!,()=>{}){Clock=f.Clock};
        restart.SelectCharacter(1);
        restart.Fixture(db,stock);
        JObject Status()=>JObject.Parse(restart.Handle(JsonConvert.SerializeObject(new{Op="status",r.Id})));
        Check((bool?)Status()["Review"]==true && restart.inFlight==null,"uncertain after restart");
        stock.Bags[901]+=40;
        Check((bool?)Status()["Review"]==true,"no payment proof");
        stock.Wallet[1]-=400;
        Check((string?)Status()["Status"]=="Completed" && (int?)Status()["Quantity"]==40 &&
            restart.Book!.Budgets[1].Spent==400,"verified exact gain and payment only once");
        Check(JObject.Parse(restart.Handle(JsonConvert.SerializeObject(request)))["Spent"]!.Value<int>()==400 &&
            restart.inFlight==null && restart.Book!.Budgets[1].Spent==400,"idempotent replay");
        restart.SelectCharacter(2);
        Check((string?)Status()["Status"]=="Failed","character isolation");
        Console.WriteLine($"PASS {count} vendor sourcing, IPC, budget, handoff and interruption checks");
    }
}
