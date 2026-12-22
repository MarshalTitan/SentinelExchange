using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using System.Text.Json;
using static SentinelCore.UI.Obsidian;

namespace SentinelExchange;

internal sealed partial class Feature
{
    private uint compareId;
    private static string When(long gap,double? rate) => gap<=0?"Now":rate is >0?$"~{gap/rate.Value:F1}h":"Unknown";
    private void CompareClients(uint id)
    {
        comparison="No other client balances reported";
        try
        {
            var fn=pi?.GetIpcSubscriber<uint,string>("Sentinel.SentinelRoster.Compare.v1");
            if(fn?.HasFunction!=true || fn.InvokeFunc(id) is not {Length:>0 and <65536} s)return;
            var values=JsonSerializer.Deserialize<Compared[]>(s)?.Where(x=>x.Balance>=0).Take(8).ToArray();
            if(values is {Length:>0})comparison=string.Join(" | ",values.Select(x=>
                $"Slot {x.Slot} · {x.Balance:N0}"+(x.Cap>0?$"/{x.Cap:N0}":"")+$" · {DateTimeOffset.FromUnixTimeSeconds(x.ObservedUnix).LocalDateTime:g}"));
        }catch{}
    }
    private void Planner(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Currency planner","Review spending and earning estimates before visiting a vendor.",167);
        if(c.Button("issue","Report Issue",c.Width-164,8,160,41))
            Tell(pi!=null && PlanningPort.Report(pi,Identity)?"Review in Rewind":"Enable Rewind for incident reports.");
        var totals=CurrencyPlan.Needs(j,db,stock);
        float y=113;
        void Text(string s,uint tint=Silver){ c.Text(s,8,y+16,19,c.Width-16,tint);y+=35; }
        if(!stock.Ready){Text("Balance unavailable. Return to the open world to refresh.");End(c,y);return;}
        if(Search(c,y,"Find a currency or token",ref currencySearch))forecastOffset=0;
        y+=54;
        var entries=db.Currencies.Where(x=>Contains(db.Name(x),currencySearch)).OrderByDescending(i=>High(i,j))
            .ThenByDescending(i=>totals.ContainsKey(i)).ThenByDescending(i=>Funds(i)>0).ToArray();
        Pager(c,y,ref forecastOffset,entries.Length,4);
        if(entries.Length>4)y+=57;
        foreach(var id in entries.Skip(forecastOffset).Take(4))
        {
            var limit=Cap(id);
            c.Fill(0,y,c.Width,69,Panel,10);
            c.Text(db.Name(id),12,y+22,21,c.Width-192,id==budgetId?Mint:Ink,true);
            c.Text((Funds(id)?.ToString("N0")??"Unknown")+(limit>0?$" / {limit:N0}":"")+(High(id,j)?"  ·  Near cap":""),12,y+49,18,c.Width-189,High(id,j)?Gold:Silver);
            if(c.Button("view"+id,id==budgetId?"Selected":"Plan",c.Width-156,y+13,146,41))
            {budgetId=id;comparison="";resetSpend=false;compareId=0;}
            y+=76;
        }
        if(budgetId==0)budgetId=entries.FirstOrDefault();
        if(budgetId>0)
        {
            var id=budgetId;var amount=Funds(id);
            var budget=j.Budgets.GetValueOrDefault(id)??new Budget();
            var cap=Cap(id);
            var rate=CurrencyPlan.NetRate(j.Trends.GetValueOrDefault(id)??[]);
            Text(db.Name(id)+" · net trend across short observed intervals",Ink);
            Text((rate is >0?$"~{rate:N0} / h":"Rate unknown")+
                "  ·  Cap ETA "+(amount!=null&&cap>0?When(cap.Value-amount.Value,rate):"unknown")+
                $"  ·  Spent {j.History.Values.Where(r=>r.Currency==id&&r.Status=="Completed").Sum(r=>(long)r.Spent):N0} verified");
            if(inFlight==null&&!auto)
            {
                void Edit(string label,int before,Action<int> update)
                {
                    int n=before;
                    Field(c,y,label,()=>{if(ImGui.InputInt("##value",ref n,0,0))
                    {update(Math.Clamp(n,0,999999999));j.Budgets[id]=budget;Changed();}});
                    y+=50;
                }
                Edit("Keep in wallet",budget.Reserve,n=>budget.Reserve=n);
                Edit("Budget · 0 unlimited",budget.Limit,n=>budget.Limit=n);
                Edit("Reward per run · optional",budget.YieldPerRun,n=>budget.YieldPerRun=n);
                if(c.Button("clearspent",resetSpend?"Confirm reset":"Reset budget spent",3,y,212,42))
                {
                    if(resetSpend){budget.Spent=0;Changed();}
                    resetSpend=!resetSpend;
                }
                if(c.Button("compare","Compare clients",226,y,184,42))CompareClients(id);
                y+=55;
            }
            if(comparison!="")foreach(var line in comparison.Split(" | "))Text(line);
            Text($"Verified since budget set · {budget.Spent:N0}   /   Remaining · "+(budget.Limit>0?$"{budget.Remaining:N0}":"Unlimited"));
            long target=totals.GetValueOrDefault(id);
            if(amount!=null && target>0)
            {
                long shortBy=Math.Max(0,target+budget.Reserve-amount.Value);
                Text($"Active list {target:N0}  ·  Need {shortBy:N0}  ·  ETA {When(shortBy,rate)}  ·  Runs {CurrencyPlan.RemainingRuns(shortBy,budget.YieldPerRun)?.ToString()??"unknown"}",target>budget.Remaining?Gold:Mint);
                if(target>budget.Remaining)Text("The active list exceeds the remaining currency budget.",Gold);
            }
            if(High(id,j))
            {
                Text("Near cap · review these saved rewards first",Gold);
                var matches=j.Wishlist.Where(x=>Ownership(x)!=true && stock.Held(x)==0)
                    .SelectMany(i=>CurrencyPlan.Ranked(db.ByItem.GetValueOrDefault(i)??[],1))
                    .Where(o=>o.Prices[0].Item==id && CanPlan(o,j)).Take(3).ToArray();
                foreach(var o in matches)
                {
                    if(c.Button("cap"+o.Key,db.Name(o.Item)+" · "+o.Prices[0].Cost,4,y,c.Width-8,41))Select(o);
                    y+=52;
                }
                if(matches.Length==0&&c.Button("explore","Browse rewards paid with this currency",4,y,c.Width-8,41))Browse(id);
                if(matches.Length==0)y+=53;
            }
        }
        y+=14;
        Text("Reward roadmap  ·  ordered by list, then wishlist",Ink);
        var goals=(compareId==0?Array.Empty<uint>():[compareId]).Concat(
            j.Current.Lines.Where(x=>x.Enabled && db.ByKey.ContainsKey(x.Offer)).Select(x=>db.ByKey[x.Offer].Item))
            .Concat(j.Wishlist).Distinct().ToArray();
        Text($"Wishlist · {j.Wishlist.Count(id=>Ownership(id)==true || stock.Held(id)>0)} of {j.Wishlist.Count} unlocked or held");
        Text("Prices compare whole bundles within one currency. Check unlocks and vendor access.");
        if(goals.Length==0)Text("Save rewards or add them to a shopping list to compare offers.");
        Pager(c,y,ref goalOffset,goals.Length,4);
        if(goals.Length>4)y+=56;
        foreach(var item in goals.Skip(goalOffset).Take(4))
        {
            var rows=j.Current.Lines.Where(x=>x.Enabled && db.ByKey.GetValueOrDefault(x.Offer)?.Item==item).ToArray();
            int wanted=(int)Math.Min(999999999,rows.Sum(x=>(long)x.Left(stock.Held(item))));
            Text($"{db.Name(item)}  ·  "+(rows.Length>0?$"{wanted} remaining":stock.Held(item)>0 || Ownership(item)==true?"Held or unlocked":"Wishlist or comparison"),Mint);
            var offers=CurrencyPlan.Ranked(db.ByItem.GetValueOrDefault(item)??[],Math.Max(1,wanted)).GroupBy(o=>o.Prices[0].Item).ToArray();
            if(offers.Length==0)Text("No comparable single-currency offers. See Rewards for bundles.");
            foreach(var options in offers.Take(8))
            {
                var o=options.First();
                var id=options.Key;
                var cost=CurrencyPlan.Cost(o,Math.Max(1,wanted));
                var rule=j.Budgets.GetValueOrDefault(id)??new Budget();
                var rate=CurrencyPlan.NetRate(j.Trends.GetValueOrDefault(id)??[]);
                var forecast=Funds(id) is int value?When(cost+rule.Reserve-value,rate):"Unknown";
                var seller=db.Sellers.GetValueOrDefault(o.Shop)?.FirstOrDefault()?.Name??o.Store;
                c.Fill(0,y,c.Width,90,Panel,8);
                c.Text($"From {cost:N0} {db.Name(id)}  ·  {options.Count()} offers",14,y+20,18,c.Width-159,Ink,true);
                c.Text(seller,14,y+45,18,c.Width-159,Silver);
                c.Text(cost>rule.Remaining?"Above budget":$"ETA {forecast} · before other purchases",14,y+70,17,c.Width-159,Silver);
                if(c.Button($"reward{item}-{id}","Vendors",c.Width-128,y+24,119,40))Select(o);
                y+=97;
            }
        }
        End(c,y+12);
    }
}
