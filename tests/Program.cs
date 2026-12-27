using SentinelExchange;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

int checks=0;
AppraiserTests.Run(); RestockShopTests.Run(); VendorTests.Run();
void Check(bool pass,string reason)
{
    if(!pass)throw new InvalidOperationException(reason);
    ++checks; Console.WriteLine("PASS "+reason);
}
Check(Feature.TravelReleased(),"Local purchases require no navigation plugin");
using(var travel=new SentinelCore.Navigation.MtrLease("SentinelWorkshop",45))
{
    Check(travel.Acquire() && !Feature.TravelReleased(),"Do not process automatic receipts during Workshop travel");
    travel.Release();
    Check(Feature.TravelReleased(),"Workshop releases travel before the verified shop handoff");
}
using(var other=new SentinelCore.Navigation.MtrLease("SentinelTrain",65))
    Check(other.Acquire() && !Feature.TravelReleased(),"Block automatic receipts during another active route");
var options=new Settings();
using var f=Demo.Create(options);
var data=f.db;var s=f.stock;var j=f.Book!;
s.SampledAt = Environment.TickCount64;
var planBudget=new Budget{Reserve=4,Limit=20,Spent=12};
Check(planBudget.Allows(12,8)&&!planBudget.Allows(11,8)&&!planBudget.Allows(20,9),"currency spending boundaries");
Check(CurrencyPlan.NetRate([new(0,1),new(300,5),new(600,11)])==60 && CurrencyPlan.NetRate([new(0,1),new(300,5),new(3600,11)])==null,"net per hour ignores long gaps");
Check(CurrencyPlan.RemainingRuns(19,8)==3 && CurrencyPlan.RemainingRuns(1,0)==null,"unknown reward yield");
var plans=CurrencyPlan.Ranked([new Offer(500,3,1,"A",[new(3,8)]),new Offer(500,2,2,"B",[new(3,6)])],4).ToArray();
Check(plans[0].Shop==2 && CurrencyPlan.Cost(plans[0],4)==12,"cost uses whole bundles");
Check(CurrencyPlan.Needs(j,data,s)[1]==500,"enabled shopping items expose payment needs");
var protectedLine=new Receipt{Item=901,Currency=1,Shop=3,Requested=1,Offer=data.ByItem[901][0].Key,Limit=10};
j.Budgets[1]=new Budget{Limit=9};
Check(Policy.Check(protectedLine,data,s,j,null)?.Contains("budget")==true,"global budget guards native and manual routes");
j.Budgets.Clear();
var card = f.Describe(j);
Check(card.Contains("Purple Crafters") && card.Contains($"{3750:N0}") && card.Contains($"{5263372:N0}") &&
    card.EndsWith("List 1/1 · 4 entries · 3 saved") && !card.Contains(j.Current.Label) &&
    card.Length <= 160 && card.Split('\n').Length == 2, "Hub prioritizes active list balances and protects custom list labels");
s.SampledAt -= 5100;
Check(f.Describe(j).StartsWith("Balances unavailable"), "Never display expired balances as current");
s.SampledAt = Environment.TickCount64;
s.Wallet[33913] = 0;
Check(f.Describe(j).Contains("Scrip 0"), "An observed empty balance is explicit");
s.Wallet.Remove(33913);
Check(!f.Describe(j).Contains("Scrip 0"), "Unavailable balances do not become zero");
s.Wallet[33913] = 3750;
Check(j.ReviewEach,"Each purchase requires review by default");
Check(options.Theme==SentinelCore.UI.Obsidian.Theme,"Obsidian default");
Check(options.Open(1)==j && options.Open(2)!=j,"Character isolation");
Check(data.ByItem[900].Single().Affordable(s.Wallet)==true,"Affordable permanent reward");
Check(data.ByItem[907].Single().Affordable(s.Wallet)==true,"Multi-currency offer with two sufficient balances");
s.Wallet.Remove(800);
Check(data.ByItem[907].Single().Affordable(s.Wallet)==null,"Missing input is unknown");
s.Wallet[800]=1;
Check(data.ByItem[907].Single().Affordable(s.Wallet)==false,"One insufficient currency blocks a mixed offer");
Check(new Offer(902,1,4,"Unknown",[new(0,20)]).Affordable(s.Wallet)==null,"Unresolved currency is never free");
var quality=new Offer(902,1,4,"HQ",[new(800,20,Hq:true)]);
Check(Catalog.Resolve(800,1,[],[])==800&&!quality.Simple&&quality.Affordable(s.Wallet,s.Hq)==false,"Normal items cannot satisfy an HQ requirement");
Check(quality.Affordable(s.Wallet,new Dictionary<uint,int>{{800,20}})==true,"HQ inventory is counted separately");
Check(Catalog.Resolve(1,2,new(){{1,28}},[])==28,"Live tomestone aliases");
Check(Catalog.Resolve(2,3,[],new(){{2,33913}})==33913,"Special currency aliases");
Check(Catalog.Resolve(5,3,[],[])==0,"Missing scrip slot does not become shards");
Check(Good.Classify(66,0,false,"")==Group.Housing&&Good.Classify(94,0,false,"")==Group.Rolls,"Category filters");
var line=j.Current.Lines[1];var bait=data.ByItem[901].Single();
Check(line.Next(bait,12,500,100,false)==50,"Exact quantity independent of existing stock");
line.Maintain=true;Check(line.Next(bait,12,500,100,false)==38,"Maintain order subtracts inventory");
line.Maintain=false;line.Reserve=10;
Check(line.Next(bait,12,500,100,false)==0,"No unauthorized partial spending");
line.Partial=true;Check(line.Next(bait,12,500,100,false)==49,"Authorized partial purchase observes reserve");
Check(line.Next(bait,12,500,40,false)==40,"Partial quantity observes remaining inventory space");
line.Reserve=0;
Receipt Buy(uint item,int n,int limit)
{
    var offer=data.ByItem[item].Single();
    return new Receipt{Id=Guid.NewGuid(),Item=item,Requested=n,Currency=offer.Prices[0].Item,Shop=offer.Shop,Offer=offer.Key,Limit=limit};
}
var one=Buy(900,1,500);
Check(Policy.Check(one,data,s,j,true)!=null,"Known permanent unlock cannot be purchased again");
Check(Policy.Check(one,data,s,j,false)==null,"One missing unlock with exact payment");
one.Status="Purchasing";
Check(!one.Observe(1,3750,null)&&!one.Observe(0,3250,null),"A single changed balance is not a receipt");
Check(one.Observe(1,3250,null)&&one.Quantity==1&&one.Spent==500,"One reward with exact balance and inventory deltas");
Check(!one.Observe(1,3250,null),"Acknowledgement cannot replay");
Check(Policy.Check(Buy(905,3,90),data,s,j,null)!=null,"Reject fractional bundles");
Check(Policy.Check(Buy(901,50,499),data,s,j,null)!=null,"Cost over authorized limit");
var quote=Buy(901,50,501);quote.Workshop=true;
Check(Policy.Check(quote,data,s,j,null)!=null,"Workshop quote must match exact total");
var order=Buy(901,50,500);order.Line=line.Id;
s.Free=j.FreeSlots;
Check(Policy.Check(order,data,s,j,null)=="InventoryFull","Protect free slots");
s.Slack[901]=50;
Check(Policy.Check(order,data,s,j,null)==null,"Account for existing stack space");
order.Status="Purchasing";
Check(!order.Observe(62,order.Funds-501,line),"Wrong purchase total rejected");
Check(order.Observe(62,order.Funds-500,line)&&line.Purchased==50&&line.Spent==500,"Fifty consumables verified exactly once");
Check(line.Left(0)==0&&line.Next(bait,0,5000,100,false)==0,"Consumption never reopens a one-time purchase");
s.Free=9;
var t=new Receipt{Id=Guid.NewGuid(),Item=804,Requested=1,Currency=33913,TurnIn=true};
s.Wallet[33913]=3851;
Check(Policy.Check(t,data,s,j,null)=="CurrencyCapped","Pause before the next appraisal would overflow");
s.Wallet[33913]=3850;
Check(Policy.Check(t,data,s,j,null)==null&&t.Expected==150,"Highest tier can reach cap exactly");
t.Shop=22;
Check(!Policy.CanSubmitAppraisal(t,data,s),"Mixed collectables require manual verification");
s.Ratings.Remove(805);s.Ratings.Remove(806);
Check(Policy.CanSubmitAppraisal(t,data,s),"Selected single eligible item at exact cap");
s.Ratings[804].Add(100); s.Bags[804]=2;t.MinRating=151;
Check(!Policy.CanSubmitAppraisal(t,data,s),"Lower tier copy cannot be silently substituted");
s.Ratings[804].Remove(100);s.Bags[804]=1;
s.Wallet[33913]++;
Check(!Policy.CanSubmitAppraisal(t,data,s),"Changed balance disarms appraisal");
s.Wallet[33913]--;
t.Status="TurningIn";
Check(!t.Observe(0,3999,null)&&t.Observe(0,4000,null)&&t.Earned==150,"Verify one turn-in with actual earnings");
Check(data.Appraisals[0].Reward(49)==0&&data.Appraisals[0].Reward(50)==75&&data.Appraisals[0].Reward(100)==100,"Tier boundaries");
s.Wallet[33913]=3750;
JObject Ask(object q)=>JObject.Parse(f.Handle(JsonConvert.SerializeObject(q)));
{
    const uint npc=1013396, shop=3866626;
    var delivery=new Receipt{Id=Guid.NewGuid(),Item=804,Requested=1,Currency=33913,TurnIn=true,
        Shop=shop,Npc=npc,ExpectedHeld=1,MinRating=50,Workshop=true};
    var row=data.Appraisals.First(a=>a.Item==804) with {Shop=shop};
    data.Appraisals.Add(row);
    var route=Ask(new{Op="deliveryInfo",Item=804});
    Check((int?)route["Cap"]==4000 && (int?)route["Npc"]==npc && (int?)route["Rows"]![0]!["Shop"]==shop,"Appraiser and scrip wallet preflight");
    s.Ratings[805]=[150];
    Check(Feature.ValidAutomaticOrder(delivery,data,s) && Policy.Check(delivery,data,s,j,null)==null &&
        Policy.CanSubmitAppraisal(delivery,data,s),"Exact automatic order can coexist with a different collectable");
    delivery.ExpectedHeld++;
    Check(!Feature.ValidAutomaticOrder(delivery,data,s) && !Policy.CanSubmitAppraisal(delivery,data,s),"No authority over extra copies");
    delivery.ExpectedHeld--;
    delivery.Npc++;
    Check(!Feature.ValidAutomaticOrder(delivery,data,s),"Mismatched vendor refused");
    Check((string?)Ask(new{Op="deliver",delivery.Id,Item=804,Currency=33913,Shop=shop,Npc=npc,ExpectedHeld=1,MinRating=50,Quantity=1})["Status"]=="Failed" && f.inFlight==null,
        "No live approval means no delivery");
    data.Appraisals.Remove(row);
    s.Ratings.Remove(805);
}
var key=Guid.NewGuid();
var request=new { Op="buy",Id=key,Item=900,Shop=4,Currency=33913,Limit=500,Quantity=1 };
Check((int?)Ask(new{Op="search",Item=900})["Rows"]![0]!["Cost"]==500,"Search returns exact item, vendor and price");
Check((uint?)Ask(new{Op="appraisals",Item=804})["Rows"]![0]!["Currency"]==33913,"Workshop can resolve a collectable");
Check(Ask(new{Op="search",Item=907})["Rows"]!.Count()==0,"Workshop never receives ambiguous multi-currency offers");
Check((int?)Ask(new{Op="balance",Currency=33913})["Cap"]==4000,"IPC supplies actual cap");
Check((string?)Ask(request)["Status"]=="Accepted"&&f.inFlight?.Issued==false,"Workshop cannot immediately trigger spending");
int count=j.History.Count;
Check((string?)Ask(request)["Status"]=="Accepted"&&j.History.Count==count,"Duplicate ID returns same request");
Check((string?)Ask(request with{Quantity=2})["Status"]=="Failed","Changed request cannot hijack a transaction ID");
f.inFlight!.Status="Purchasing";f.inFlight.Issued=true;
var persisted=JsonConvert.SerializeObject(options);
var recovered=JsonConvert.DeserializeObject<Settings>(persisted)!;
using var restart=new Feature(recovered,()=>{});
restart.SelectCharacter(1);
Check(restart.Book!.History[key] is {Review:true,Pending:false}&&restart.inFlight==null,"Interrupted purchase is blocked after reload");
Check(restart.Handle(JsonConvert.SerializeObject(request)).Contains("Interrupted"),"Replayed IPC receives interrupted outcome without dispatch");
Check(restart.Book!.Current.Lines[1].Purchased==50,"Purchased quantities survive reload");
Check((string?)Ask(new{Op="cancel",Id=key})["Status"]=="Cancelled","Cancel disarms purchase");
Check((string?)Ask(request)["Status"]=="Cancelled","Cancelled ID remains consumed");
Check((string?)Ask(request with{Id=Guid.NewGuid()})["Status"]=="Failed","Unresolved prior delivery blocks a new request");
f.SelectCharacter(2);
Check((string?)Ask(new{Op="status",Id=key})["Status"]=="Failed","No cross-character history lookup");
Check(f.Summary().StartsWith("Balances unavailable") && !f.Summary().Contains("Crafters"), "Hub clears old balances on character change");
Check(f.owned.Count==0&&!f.stock.Ready,"Logout and character switch invalidate live readings");
Check(!f.Handle("{broken").Contains("broken"),"Malformed IPC uses a generic diagnostic");
Console.WriteLine($"{checks} Exchange checks passed.");
if(!args.Contains("--logic-only"))SurfaceTests.Run();
