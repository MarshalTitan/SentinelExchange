using Dalamud.Plugin;
using SentinelCore.Ipc;
using SentinelCore.UI;
using System.Text.Json;

namespace SentinelExchange;

public sealed class Budget
{
    public int Reserve,Limit,YieldPerRun;
    public long Spent;
    public long Remaining => Limit>0 ? Math.Max(0L,Limit-Spent) : long.MaxValue;
    public bool Allows(int balance,long amount) => Spent>=0 && Limit>=0 && Reserve>=0 && amount>0 && amount<=Remaining && (long)balance-Reserve>=amount;
}
public sealed record BalancePoint(long Utc,int Amount);

internal static class CurrencyPlan
{
    public static double? NetRate(IEnumerable<BalancePoint> history)
    {
        var points=history.OrderBy(x=>x.Utc).ToArray();
        if(points.Length<3 || points[^1].Utc-points[0].Utc<600)return null;
        double gain=0,seconds=0;int valid=0;
        for(int i=1;i<points.Length;i++)
        {
            long delta=points[i].Utc-points[i-1].Utc;
            if(delta<=0 || delta>600)continue;
            seconds+=delta;gain+=points[i].Amount-points[i-1].Amount;valid++;
        }
        return gain>0 && seconds>=600 && valid>=2 ? gain*3600/seconds : null;
    }
    public static long? RemainingRuns(long shortfall,int yield)=>shortfall<=0?0:yield>0?(shortfall-1)/yield+1:null;
    public static long Cost(Offer o,int quantity)=>quantity<=0 || !o.Simple || o.Yield<=0?0:((long)quantity+o.Yield-1)/o.Yield*o.Prices[0].Cost;
    public static IEnumerable<Offer> Ranked(Offer[] choices,int required) =>
        choices.Where(o=>o.Simple && o.Yield>0).OrderBy(o=>o.Prices[0].Item)
            .ThenBy(o=>Cost(o,required)).ThenBy(o=>o.Gate.Length>0).ThenBy(o=>o.Shop);
    public static Dictionary<uint,int> Needs(Journal j,Catalog db,Snapshot stock)
    {
        var result=new Dictionary<uint,int>();
        foreach(var line in j.Current.Lines.Where(l=>l.Enabled))
        {
            if(!db.ByKey.TryGetValue(line.Offer,out var o) || !o.Simple)continue;
            uint id=o.Prices[0].Item;
            var cost=Cost(o,line.Left(stock.Held(o.Item)));
            if(cost>0)result[id]=(int)Math.Min(int.MaxValue,result.GetValueOrDefault(id)+cost);
        }
        return result;
    }
}
internal sealed partial class Feature
{
    private const string Identity="SentinelExchange";
    private record Compared(int Slot,long Balance,long Cap,long ObservedUnix);
    private record ReceiptEvent(long At,uint Item,int Change,string Source);
    private readonly List<ReceiptEvent> recent=[];
    private long budgetAt;
    private string comparison="",currencySearch="";
    private uint budgetId;
    private int forecastOffset,goalOffset;
    private bool resetSpend;
    private bool CurrentWallet => loaded && Ready && stock.Ready && Environment.TickCount64-stock.SampledAt is >=0 and <=5000;
    private bool CheckWallet()
    {
        Interlocked.Exchange(ref summaryUntil,Environment.TickCount64+6500);
        return CurrentWallet;
    }
    private void ConnectPlan(IDalamudPluginInterface game)
    {
        void Register(string k,Func<string> fn)
        {
            var p=game.GetIpcProvider<string>($"Sentinel.{Identity}.{k}.v1");
            p.RegisterFunc(()=>{try{return framework?.IsInFrameworkUpdateThread==true && Live?fn():"";}catch{return "";}});
            releases.Push(p.UnregisterFunc);
        }
        try
        {
            var planning=new PlanningPort(game,Identity,Recommend,
                id=>Live && framework?.IsInFrameworkUpdateThread==true && id is >0 and <500000 && commands?.ProcessCommand($"/sexchange item {id}")==true,
                ()=>Book is {} j && Live ? Json(new {j.CapWarning,j.FreeSlots,j.OverlayWidth,j.OverlayHeight}):"",RestorePrefs);
            releases.Push(planning.Dispose);
            var workflow=new WorkflowPort(game,Identity,CurrentOrder,action=>
            {
                if(action!="Stop" || framework?.IsInFrameworkUpdateThread!=true || !Live || !auto && inFlight==null)return false;
                StopPending("Stopped from Hub. Check any pending shop prompt.");
                return true;
            });
            releases.Push(workflow.Dispose);
            Register("Wallet",()=>CheckWallet()?Json(stock.Wallet.Where(p=>p.Value>0 || stock.Caps.ContainsKey(p.Key) || Book!.Budgets.ContainsKey(p.Key))
                .Select(p=>new {Item=p.Key,Balance=p.Value,Cap=stock.Caps.GetValueOrDefault(p.Key,-1)})):"");
            Register("Needs",()=>Book!=null&&Book.Current.Lines.Count==0?"{}":CheckWallet()&&Book!=null?Json(CurrencyPlan.Needs(Book,db,stock)):"");
            Register("Evidence",()=>Json(recent));
            var prices=game.GetIpcProvider<uint,string>("Sentinel.SentinelExchange.Cost.v1");
            prices.RegisterFunc(id=>
            {
                if(framework?.IsInFrameworkUpdateThread!=true || !Live || !Ready || id is 0 or >=500000)return "";
                Interlocked.Exchange(ref summaryUntil,Environment.TickCount64+6500);
                if(!loaded)return "";
                return Json(CurrencyPlan.Ranked(db.ByItem.GetValueOrDefault(id)??[],1).Take(64).Select(o=>
                    new {Currency=o.Prices[0].Item,o.Prices[0].Cost,o.Yield,Seller=db.Sellers.GetValueOrDefault(o.Shop)?.FirstOrDefault()?.Name??o.Store}));
            });
            releases.Push(prices.UnregisterFunc);
        }
        catch { /* No IPC is required for manual use. */ }
    }
    private bool RestorePrefs(string json,bool apply)
    {
        if(!Live || Book==null || auto || inFlight!=null)return false;
        try
        {
            using var d=JsonDocument.Parse(json);
            var root=d.RootElement;
            if(root.EnumerateObject().Count()!=4)return false;
            int threshold=root.GetProperty("CapWarning").GetInt32(),slots=root.GetProperty("FreeSlots").GetInt32();
            var width=root.GetProperty("OverlayWidth").GetSingle();var height=root.GetProperty("OverlayHeight").GetSingle();
            if(threshold is <1 or >100 || slots is <0 or >139 || width is <200 or >3000 || height is <100 or >3000)return false;
            if(apply){Book.CapWarning=threshold;Book.FreeSlots=slots;Book.OverlayWidth=width;Book.OverlayHeight=height;Changed();}
            return true;
        }catch{return false;}
    }
    private WorkflowState CurrentOrder()
    {
        var r=inFlight;
        if(r==null && !auto)return new("Idle","Exchange");
        bool review=r?.Status=="Accepted" && !auto && !r.Delivery && !r.Restock;
        return new(review?"Waiting":"Running",r==null?"Shopping list":Clean(db.Name(r.Item)),
            review?"Review the exact transaction inside Exchange":r?.Status??"Next approved line",
            ElapsedSeconds:r==null?0:(int)Math.Clamp((Clock()-r.At).TotalSeconds,0,int.MaxValue),CanStop:true);
    }
    private void RecordReceipt(Receipt r)
    {
        if(r.Status!="Completed"||r.Quantity<=0||r.Review || Book==null)return;
        if(!r.TurnIn && Book.Budgets.TryGetValue(r.Currency,out var b))b.Spent=(long)Math.Min((decimal)long.MaxValue,b.Spent+(decimal)r.Spent);
        long at=Clock().ToUnixTimeMilliseconds();
        var source=r.TurnIn?"Appraisal":"Exchange";
        recent.Add(new(at,r.Item,r.TurnIn?-r.Quantity:r.Quantity,source));
        recent.Add(new(at,r.Currency,r.Earned-r.Spent,source));
        if(recent.Count>96)recent.RemoveRange(0,recent.Count-96);
    }
    private void RecordWallet(Journal j,long now)
    {
        if(now<budgetAt || !CurrentWallet)return;
        budgetAt=now+60000;
        var stamp=Clock().ToUnixTimeSeconds();
        var watched=stock.Caps.Keys.Concat(j.Budgets.Keys).Concat(CurrencyPlan.Needs(j,db,stock).Keys)
            .Concat(j.Wishlist.Where(db.ByItem.ContainsKey).SelectMany(x=>db.ByItem[x]).Where(x=>x.Simple).Select(x=>x.Prices[0].Item));
        bool touched=false;
        foreach(var id in watched.Distinct().Take(192))
        {
            if(Funds(id) is not int balance)continue;
            if(!j.Trends.TryGetValue(id,out var history))
            {
                if(j.Trends.Count>=256)continue;
                j.Trends[id]=history=[];
            }
            if(history.Count>0 && stamp-history[^1].Utc is >=0 and <240)continue;
            history.Add(new(stamp,balance));touched=true;
            if(history.Count>72)history.RemoveRange(0,history.Count-72);
        }
        if(touched)SaveSoon();
    }
    private IEnumerable<ActivityOffer> Recommend()
    {
        if(Book is not {} j || !CheckWallet())yield break;
        foreach(var id in stock.Caps.Keys.Where(id=>High(id,j)).Take(6))
        {
            var n=Clean(db.Name(id));
            yield return new("Daily","Review "+n,$"{Funds(id):N0} / {Cap(id):N0} held","Check vendors before more rewards",5,95,65,RowId:id);
        }
        foreach(var id in j.Wishlist.Where(x=>db.ByItem.ContainsKey(x)&&Ownership(x)!=true&&stock.Held(x)==0).Take(20))
        {
            var offer=CurrencyPlan.Ranked(db.ByItem[id],1).FirstOrDefault(o=>CanPlan(o,j));
            if(offer==null)continue;
            var cost=offer.Prices[0];
            yield return new(db.Goods.GetValueOrDefault(id)?.Group==Group.Mounts?"Mount":"Collection","Review "+Clean(db.Name(id)),
                $"Wishlist · {cost.Cost:N0} {Clean(db.Name(cost.Item))} within budget","Check vendor access and unlocks",5,High(cost.Item,j)?95:30,65,RowId:id,
                Territory:db.Sellers.GetValueOrDefault(offer.Shop)?.FirstOrDefault()?.Territory??0,GilCost:cost.Item==1?cost.Cost:-1);
        }
    }
    private bool CanPlan(Offer o,Journal j) => o.Simple && Funds(o.Prices[0].Item) is int balance && 
        (j.Budgets.GetValueOrDefault(o.Prices[0].Item)??new Budget()).Allows(balance,o.Prices[0].Cost);
}
