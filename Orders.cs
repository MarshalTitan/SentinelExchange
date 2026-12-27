using Newtonsoft.Json;

namespace SentinelExchange;

public sealed class Journal
{
    [JsonProperty(ObjectCreationHandling=ObjectCreationHandling.Replace)]
    public List<ShoppingList> Lists { get; set; } = [new()];
    public Dictionary<uint,Budget> Budgets {get;set;}=[];
    public Dictionary<uint,List<BalancePoint>> Trends {get;set;}=[];
    public int Selected { get; set; }
    public HashSet<uint> Wishlist { get; set; } = [];
    public Dictionary<Guid,Receipt> History { get; set; } = [];
    public int FreeSlots { get; set; } = 1;
    public int CapWarning { get; set; } = 90;
    public bool ReviewEach { get; set; } = true;
    public bool ContextVendors {get;set;}=true;
    public bool VendorTooltips {get;set;}
    public bool Overlay { get; set; }
    public bool OverlayMinimized { get; set; }
    public float? OverlayOpacity { get; set; }
    public float OverlayWidth { get; set; }=464;
    public float OverlayHeight { get; set; }=252;
    public float X { get; set; }=80;
    public float Y { get; set; }=140;
    internal ShoppingList Current => Lists[Math.Clamp(Selected,0,Lists.Count-1)];

    internal void OnLoad()
    {
        if(Lists.Count==0)Lists.Add(new());
        FreeSlots=Math.Clamp(FreeSlots,0,139);CapWarning=Math.Clamp(CapWarning,1,100);
        // A persisted request can never dispatch again. A sent purchase needs explicit review.
        foreach(var r in History.Values.Where(r=>r.Pending))
            r.Halt("Interrupted. Check bags and balance before requesting a new transaction.");
    }
}

public sealed class ShoppingList
{
    public string Label {get;set;}="Shopping list";
    public List<Entry> Lines {get;set;}=[];
}
public sealed class Entry
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public bool Enabled {get;set;}=true;
    public string Offer {get;set;}="";
    public int Quantity {get;set;}=1;
    public int Purchased {get;set;}
    public bool Maintain {get;set;}
    public int Reserve {get;set;}
    public int Limit {get;set;}
    public long Spent {get;set;}
    public bool Partial {get;set;}
    public bool SkipOwned {get;set;}=true;
    internal int Left(int have)=>Math.Max(0,Quantity-(Maintain?have:Purchased));
    internal int Next(Offer o,int have,int balance,int room,bool? owned)
    {
        if(Spent<0||Purchased<0||Quantity<1||room<0||have<0||balance<0||!o.Simple||!Enabled||o.Yield<1||Limit<1||Reserve<0||SkipOwned&&owned==true)return 0;
        long funds=Math.Min((long)balance-Reserve,Limit-Spent);
        var left=Left(have);
        int stacks=(int)Math.Min(99,Math.Min(Math.Max(0,funds)/o.Prices[0].Cost,Math.Min(room,left)/o.Yield));
        return Partial||stacks*o.Yield==left?stacks*o.Yield:0;
    }
}
internal sealed record Request(string Op,string Id="",string Search="",uint Item=0,uint Currency=0,uint Shop=0,
    int Quantity=0,int Limit=0,int Reserve=0,int Offset=0,uint Territory=0,int MinRating=0,uint Npc=0,int ExpectedHeld=0,
    bool RestockOnly=false,int Cost=0,int Yield=0);
public sealed class Receipt
{
    public Guid Id {get;set;}
    public Guid Line {get;set;}
    public string Status {get;set;}="Accepted";
    public string Message {get;set;}="Review this request in Exchange.";
    public string Offer {get;set;}="";
    public int Requested {get;set;}
    public int Quantity {get;set;}
    public int Expected {get;set;}
    public int Minimum {get;set;}
    public int MinRating {get;set;}
    public int Limit {get;set;}
    public int Reserve {get;set;}
    public int Spent {get;set;}
    public int Earned {get;set;}
    public int? Balance {get;set;}
    public int? Cap {get;set;}
    public uint Item {get;set;}
    public uint Currency {get;set;}
    public uint Shop {get;set;}
    public bool TurnIn {get;set;}
    public bool Workshop {get;set;}
    public uint Npc {get;set;}
    public int ExpectedHeld {get;set;}
    [JsonIgnore] internal bool Delivery => Workshop && TurnIn && Npc!=0;
    public bool Material {get;set;}
    [JsonIgnore] internal bool Restock => Workshop && !TurnIn && Npc!=0 && !Material;
    [JsonIgnore] internal bool Automatic => Delivery || Restock || Material;
    public int Before {get;set;}
    public int Funds {get;set;}
    public int[] AllowedRewards {get;set;}=[];
    public DateTimeOffset At {get;set;}
    public uint Territory {get;set;}
    public bool Issued {get;set;}
    public bool Review {get;set;}
    [JsonIgnore] public bool Pending=>Status is "Accepted" or "Purchasing" or "TurningIn" or "Interacting";
    internal void Halt(string reason,string status="Failed")
    {
        if(!Pending)return;
        Review=Status is "Purchasing" or "TurningIn" || Issued;
        Status=status;
        Message=reason;
    }
    // Reconciliation never dispatches a second request. Exact, recent deltas only.
    internal bool Reconcile(int held,int balance, DateTimeOffset now)
    {
        if(!Review || !Issued || !Material || !Workshop || TurnIn || Status=="Completed" ||
           Currency!=1 || Requested is <1 or >99 || Expected!=Limit || Expected<=0 ||
           now<At || now-At>TimeSpan.FromMinutes(5))return false;
        string previous=Status;
        Status="Purchasing";
        if(!Observe(held,balance,null)){Status=previous;return false;}
        Review=false;
        Message="Verified bag and wallet changes after interruption.";
        return true;
    }
    internal bool Observe(int held,int balance,Entry? line)
    {
        if(Status is not ("Purchasing" or "TurningIn"))return false;
        long itemChange=(long)held-Before, money=(long)balance-Funds;
        if(TurnIn)
        {
            if(itemChange!=-1||money<=0||money>int.MaxValue||!AllowedRewards.Contains((int)money))return false;
            Earned=(int)money;
        }
        else
        {
            if(itemChange!=Requested||money!=-Expected||Expected<1||balance<Reserve)return false;
            Spent=Expected;
        }
        Status="Completed"; Message="Verified exact item and currency changes.";
        Quantity=Requested;Balance=balance;
        if(Line!=Guid.Empty && Line==line?.Id)
        {
            line.Purchased=(int)Math.Min(int.MaxValue,(long)line.Purchased+Quantity);
            line.Spent+=Spent;
        }
        return true;
    }
}
internal sealed class Snapshot
{
    public long SampledAt;
    public Dictionary<uint,int> Wallet=[];
    public Dictionary<uint,int> Caps=[];
    public Dictionary<uint,int> Bags=[];
    public Dictionary<uint,int> Nq=[];
    public Dictionary<uint,int> Hq=[];
    public Dictionary<uint,List<int>> Ratings=[];
    public Dictionary<uint,int> Slack=[];
    public bool Ready;
    public int Free;
    public int Held(uint id)=>Bags.GetValueOrDefault(id);
    public int Room(Good g,int reserve)=>(int)Math.Min(int.MaxValue,
        Math.Max(0L,Free-reserve)*g.Stack+Slack.GetValueOrDefault(g.Id));
}

internal static class Policy
{
    // The native appraiser chooses a copy. Do not assume which one. Every possible copy
    // must be an authorized item at or above the requested tier, with room for its payout.
    internal static bool CanSubmitAppraisal(Receipt r,Catalog db,Snapshot s)
    {
        if(!r.TurnIn||!s.Ready||r.Requested!=1||r.Shop==0||!db.Scrips.Contains(r.Currency)||
            (!r.Delivery && s.Ratings.Count!=1)||!s.Ratings.TryGetValue(r.Item,out var held)||held.Count==0||
            r.Delivery && (r.ExpectedHeld!=held.Count || r.Before!=held.Count)||
            held.Count!=s.Held(r.Item)||!s.Caps.TryGetValue(r.Currency,out var cap)||
            !s.Wallet.TryGetValue(r.Currency,out var funds)||r.Funds!=funds||r.Cap!=cap)return false;
        var tiers=db.Appraisals.Where(x=>x.Item==r.Item&&x.Shop==r.Shop).Take(2).ToArray();
        return tiers.Length==1 && tiers[0].Currency==r.Currency && held.All(v=>
            v>=r.MinRating && tiers[0].Reward(v) is var payout && payout>0 && r.AllowedRewards.Contains(payout) &&
            SentinelCore.Ipc.Production.CanReceive(funds,cap,payout));
    }

    internal static string? Check(Receipt r,Catalog db,Snapshot s,Journal j,bool? unlocked)
    {
        if(!s.Ready||!s.Wallet.TryGetValue(r.Currency,out var funds))return "Balance unavailable";
        if(!db.Goods.TryGetValue(r.Item,out var good)||r.Requested<=0||r.Item==r.Currency||r.Reserve<0)return "Invalid request";
        if(r.Material && !Feature.ValidAutomaticOrder(r,db,s))return "Material quote, vendor or stock changed";
        r.Balance=r.Funds=funds;
        r.Before=s.Held(r.Item);
        r.Cap=s.Caps.TryGetValue(r.Currency,out int max)?max:null;
        if(r.TurnIn)
        {
            if(r.Requested!=1 || r.MinRating<0 || !s.Ratings.TryGetValue(r.Item,out var ratings))return "Collectable unavailable";
            if(r.Delivery && (r.ExpectedHeld<=0 || r.Before!=r.ExpectedHeld || ratings.Count!=r.ExpectedHeld))
                return "Bag count changed. Check the Workshop order.";
            var options=db.Appraisals.Where(x=>x.Item==r.Item && x.Currency==r.Currency && (r.Shop==0||r.Shop==x.Shop)).ToArray();
            if(options.Length==0)return "Appraisal unavailable";
            var allowed=options.SelectMany(x=>ratings.Where(y=>y>=r.MinRating).Select(x.Reward)).Where(x=>x>0).Distinct().ToArray();
            if(allowed.Length==0)return "Collectability too low";
            if(r.Cap is not >0)return "Currency cap unavailable";
            if(!SentinelCore.Ipc.Production.CanReceive(funds,r.Cap.Value,allowed.Max()))return "CurrencyCapped";
            r.Minimum=allowed.Min();r.Expected=allowed.Max();r.AllowedRewards=allowed;
            return null;
        }
        if(!db.ByKey.TryGetValue(r.Offer,out var o)||!o.Simple||o.Shop!=r.Shop||o.Item!=r.Item||o.Prices[0].Item!=r.Currency||
            o.Yield<1||r.Requested%o.Yield!=0||r.Requested/o.Yield>99)return "Unavailable offer or invalid quantity";
        if(good.Unique && (r.Before>0||r.Requested>1))return "Unique item already held or invalid quantity";
        if(unlocked==true)return "Permanent unlock already owned";
        if(unlocked==false && (r.Before>0||r.Requested>1))return "One copy only for a permanent unlock";
        var cost=(long)o.Prices[0].Cost*(r.Requested/o.Yield);
        if(cost>r.Limit||cost>int.MaxValue||cost<1||r.Workshop&&cost!=r.Limit)return "Spending limit exceeded";
        if(funds-cost<r.Reserve)return "InsufficientCurrency";
        if(s.Room(good,j.FreeSlots)<r.Requested)return "InventoryFull";
        if(j.Budgets.TryGetValue(r.Currency,out var budget) && !budget.Allows(funds,cost))
            return "Currency spending budget or reserve reached.";
        r.Expected=(int)cost;
        return null;
    }
}
