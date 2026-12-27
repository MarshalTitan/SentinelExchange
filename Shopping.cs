using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelExchange;

internal sealed partial class Feature
{
    private void Shopping(ObsidianCanvas c,Journal j)
    {
        if(inFlight is {} r){Review(c,r);return;}
        if(auto)
        {
            Heading(c,"Approved purchases","Waiting for the next verified offer in the same shop.");
            if(c.Button("stop","Stop list",4,118,160,43,color:Danger))StopPending("List stopped.");
            End(c,180);return;
        }
        if(edit!=null&&j.Current.Lines.Contains(edit)){EditLine(c,j,edit);return;}
        var list=j.Current;
        Heading(c,"Shopping lists","Review one line or run the enabled entries for one open vendor.",184);
        if(c.Button("add","Rewards",c.Width-179,8,176,42,ObsidianIcon.Plus,Mint))Browse();
        c.Cursor(4,109);ImGui.SetNextItemWidth((c.Width-326)*c.Scale);
        var names=j.Lists.Select((l,i)=>$"{i+1} · {l.Label}").ToArray();
        int index=j.Selected;
        if(ImGui.Combo("##lists",ref index,names,names.Length))
        {j.Selected=index;lineOffset=listPrompt=0;Changed();return;}
        if(c.Button("new","New list",c.Width-302,105,138,44))
        {
            j.Lists.Add(new());j.Selected=j.Lists.Count-1;lineOffset=listPrompt=0;Changed();return;
        }
        if(c.Button("delete",listPrompt==2?"Confirm":"Delete list",c.Width-155,105,150,44,color:listPrompt==2?Danger:Silver))
        {
            if(listPrompt==2){j.Lists.RemoveAt(j.Selected);if(j.Lists.Count==0)j.Lists.Add(new());j.Selected=lineOffset=listPrompt=0;Changed();return;}
            listPrompt=2;
        }
        var title=list.Label;
        Field(c,164,"List name",()=>{if(ImGui.InputText("##name",ref title,50)){list.Label=string.Concat(title.Where(x=>!char.IsControl(x))).Replace("##","＃＃");Changed();}});
        var missing=list.Lines.Any(e=>e.Enabled&&!db.ByKey.ContainsKey(e.Offer));
        var enabled=list.Lines.Where(e=>e.Enabled&&db.ByKey.TryGetValue(e.Offer,out var offer)&&offer.Simple&&
            e.Left(stock.Held(offer.Item))>0&&Ownership(offer.Item)!=true).ToArray();
        var totals=enabled.GroupBy(e=>db.ByKey[e.Offer].Prices[0].Item).Select(g=>
        {
            long total=g.Sum(x=>{var o=db.ByKey[x.Offer];return (long)o.Prices[0].Cost*x.Left(stock.Held(o.Item))/o.Yield;});
            return $"{total:N0} {db.Name(g.Key)}";
        });
        c.Text(enabled.Length==0?"No enabled entries":string.Join("   ·   ",totals),4,235,20,c.Width-10,Mint,true);
        if(listPrompt==1&&!j.ReviewEach)
        {
            var b=Card(c,276,277,"Review this list",ObsidianIcon.BagCheck);
            b.Text("Submit one purchase per enabled row at the current vendor.",18,96,19,b.Width-36);
            b.Text("Each payment is limited by its saved maximum and reserve.",18,131,19,b.Width-36,Silver);
            b.Text("Wrong offer, price, missing items or timeout stops the list.",18,165,19,b.Width-36,Gold);
            if(b.Button("approve","Approve and run",18,208,228,44,color:Mint))
            {
                listPrompt=0;
                if(!CanStart||missing||enabled.Length==0||enabled.Any(x=>!db.ByKey[x.Offer].Simple)||enabled.Select(x=>db.ByKey[x.Offer].Shop).Distinct().Count()!=1)
                {Tell("Use one shop per list and open it before starting.");return;}
                batch.Clear();foreach(var line in enabled)batch.Enqueue(line.Id);
                autoShop=db.ByKey[enabled[0].Offer].Shop;auto=true;tickAt=nextAutomatic=0;
            }
            if(b.Button("cancel","Cancel",260,208,136,44))listPrompt=0;
            End(c,573);return;
        }
        if(enabled.Length>0)
        {
            if(missing||j.ReviewEach)c.Text(missing?"Resolve unavailable offers before approving a list.":"Review each purchase. Enable list approval in Settings.",4,287,18,c.Width-12,Silver);
            else if(c.Button("runlist","Review list",4,267,176,42,color:Mint))listPrompt=1;
        }
        Pager(c,321,ref lineOffset,list.Lines.Count,5);
        float y=list.Lines.Count>5?380:328;
        if(list.Lines.Count==0){c.Text("Add a priced offer from Rewards.",4,y+25,22,c.Width-8,Silver);y+=68;}
        foreach(var e in list.Lines.Skip(lineOffset).Take(5).ToArray())
        {
            ImGui.PushID(e.Id.GetHashCode());
            try
            {
                db.ByKey.TryGetValue(e.Offer,out var o);
                c.Fill(0,y,c.Width,112,Panel,11);
                if(o!=null)Icon(c,o.Item,15,y+51);
                c.Text(o==null?"Offer unavailable":db.Name(o.Item),72,y+23,21,c.Width-289,e.Enabled?Ink:Muted,true);
                c.Text(o==null?"Check the current shop":$"{e.Purchased} bought   ·   {e.Left(stock.Held(o.Item))} left   ·   {stock.Held(o.Item)} held",72,y+56,18,c.Width-290,Silver);
                c.Text(o==null?"":$"{PriceText(o)}   ·   {(e.Enabled?"Enabled":"Off")}",72,y+87,18,c.Width-290,Mint);
                if(c.Button("edit","Edit",c.Width-204,y+11,85,40)){edit=e;remove=null;listPrompt=0;}
                if(o!=null&&e.Enabled&&c.Button("buy","Review",c.Width-112,y+11,100,40,color:Mint))
                {
                    if(!RequestLine(j,e)&&inFlight==null)Tell("Check remaining quantity, balance, reserve, ownership and space.");
                }
                var i=list.Lines.IndexOf(e);
                int move=i>0&&c.Button("up","Up",c.Width-204,y+61,85,40)?-1:
                    i+1<list.Lines.Count&&c.Button("down","Down",c.Width-112,y+61,100,40)?1:0;
                if(move!=0){list.Lines.RemoveAt(i);list.Lines.Insert(i+move,e);Changed();}
                y+=122;
            }
            finally {ImGui.PopID();}
        }
        End(c,y);
    }

    private void EditLine(ObsidianCanvas c,Journal j,Entry e)
    {
        db.ByKey.TryGetValue(e.Offer,out var o);
        Heading(c,o==null?"Offer unavailable":db.Name(o.Item),o==null?"Add a new offer before removing this one.":
            $"{PriceText(o)} per {o.Yield}   ·   {e.Purchased} bought   ·   {e.Spent:N0} spent",114);
        if(c.Button("done","Done",c.Width-110,8,108,43)){edit=remove=null;return;}
        int qty=e.Quantity,limit=e.Limit,reserve=e.Reserve;
        Field(c,113,"Quantity",()=>{if(ImGui.InputInt("##n",ref qty,1,10)){e.Quantity=Math.Clamp(qty,1,99999);Changed();}});
        Field(c,168,"Total spend limit",()=>{if(ImGui.InputInt("##n",ref limit,0,0)){e.Limit=Math.Clamp(limit,0,999999999);Changed();}});
        Field(c,223,"Keep in wallet",()=>{if(ImGui.InputInt("##n",ref reserve,0,0)){e.Reserve=Math.Clamp(reserve,0,999999999);Changed();}});
        void Switch(string label,float y,bool value,Action<bool> change)
        {
            c.Text(label,18,y,20,c.Width-156,Ink);
            if(c.Button(label,value?"On":"Off",c.Width-120,y-19,97,38,color:value?Mint:Silver)){change(!value);Changed();}
        }
        Switch("Enabled",304,e.Enabled,b=>e.Enabled=b);
        Switch("Maintain stock instead of buying once",365,e.Maintain,b=>e.Maintain=b);
        Switch("Allow a partial purchase",426,e.Partial,b=>e.Partial=b);
        c.Text("Unlocked rewards are always skipped. Raise the limit only to authorize more spending.",14,485,18,c.Width-26,Silver);
        if(c.Button("remove",remove==e?"Confirm removal":"Remove entry",9,537,213,44,color:Danger))
        {
            if(remove==e){j.Current.Lines.Remove(e);edit=remove=null;Changed();}
            else remove=e;
        }
        End(c,612);
    }

    private void Review(ObsidianCanvas c,Receipt r)
    {
        bool waiting=r.Status=="Accepted";
        Heading(c,r.TurnIn?"Review appraisal":"Review purchase",$"{(r.Workshop?"Workshop":"Exchange")}   ·   {r.Status}   ·   {r.Id:N}");
        var b=Card(c,111,332,db.Name(r.Item),ObsidianIcon.Bag);
        Line(b,91,"Exact quantity",r.Requested.ToString());
        Line(b,135,"Currency",db.Name(r.Currency),Silver);
        Line(b,179,r.TurnIn?"Expected earnings":"Total payment",r.TurnIn?$"{r.Minimum}–{r.Expected}":r.Expected.ToString("N0"),Gold);
        Line(b,223,"Available",r.Cap!=null?$"{r.Balance:N0} / {r.Cap:N0}":$"{r.Balance:N0}");
        Line(b,267,r.TurnIn?"Minimum rating":"Keep in wallet",(r.TurnIn?r.MinRating:r.Reserve).ToString());
        b.Text(db.ByKey.TryGetValue(r.Offer,out var o)?o.Store:"Collectable Appraiser",18,307,18,b.Width-36,Silver);
        c.Text(r.Message,4,484,21,c.Width-10,Ink,true);
        c.Text(pendingInfo!=""?pendingInfo:waiting?"Open the vendor first. Manual verification watches one transaction.":"Do not repeat the purchase. Check the native window.",4,521,18,c.Width-10,Gold);
        float w=(c.Width-20)/3;
        if(waiting && !r.Automatic)
        {
            if((r.TurnIn||o!=null&&(o.Gil||db.Scrips.Contains(r.Currency)))&&c.Button("go","Submit once",0,561,w,44,color:Mint))Submit(r,true);
            if(c.Button("watch","Verify manual",w+10,561,w,44))Submit(r,false);
        }
        if(c.Button("cancel","Cancel",2*w+20,561,w,44,color:Danger))StopPending("Stopped by player. Check the in-game balance.");
        End(c,625);
    }
    private void Appraisers(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Collectable appraisals","Check each tier before you turn in one item at the appraiser.");
        if(Search(c,105,"Collectable name",ref appraisal,182)){dirty=true;appraisalOffset=0;}
        if(c.Button("mode",haveOnly?"All items":"In bags",c.Width-172,104,169,42)){haveOnly=!haveOnly;appraisalOffset=0;dirty=true;}
        Pager(c,162,ref appraisalOffset,tiers.Length,4);
        float y=tiers.Length>4?222:176;
        if(tiers.Length==0){c.Text("No matching collectables. Select All items to browse the catalog.",4,y+21,20,c.Width-10,Silver);y+=56;}
        foreach(var a in tiers.Skip(appraisalOffset).Take(4))
        {
            ImGui.PushID(a.GetHashCode());
            try
            {
                c.Fill(0,y,c.Width,160,Panel,12);Icon(c,a.Item,15,y+41);
                c.Text(db.Name(a.Item),73,y+25,22,c.Width-230,Ink,true);
                var funds=Funds(a.Currency);var cap=Cap(a.Currency);
                c.Text($"{db.Name(a.Currency)}   ·   {funds?.ToString()??"—"} / {cap?.ToString()??"—"}",73,y+61,19,c.Width-92,Silver);
                c.Text($"Rating / reward    {a.Low} / {a.First}     ·     {a.Mid} / {a.Second}     ·     {a.High} / {a.Third}",17,y+99,18,c.Width-32,Mint);
                var held=stock.Ratings.GetValueOrDefault(a.Item);
                var example=held?.Select(a.Reward).DefaultIfEmpty().Max()??0;
                var ok=example>0 && funds+example<=cap;
                c.Text(example==0?"No eligible copy in bags":ok?$"Highest observed reward +{example}":"Check cap before turning in",17,y+135,19,c.Width-140,ok?Mint:Gold);
                if(ok&&inFlight==null&&!auto&&c.Button("review","Review",c.Width-144,y+13,130,38,color:Mint))
                {
                    var r=new Receipt{Id=Guid.NewGuid(),At=Clock(),Requested=1,Shop=a.Shop,Item=a.Item,Currency=a.Currency,TurnIn=true};
                    Begin(j,r);if(r.Pending)settings.Page=2;
                }
                if(db.Sellers.GetValueOrDefault(a.Shop)?.FirstOrDefault(v=>v.Map!=0) is {} v&&c.Button("map","Map",c.Width-115,y+113,100,37))Locate(v,false);
                y+=172;
            }
            finally {ImGui.PopID();}
        }
        End(c,y);
    }
    private void History(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Transaction history","Request IDs survive reloads. An unresolved entry blocks another request for that item.");
        var receipts=j.History.Values.Reverse().Skip(historyOffset).Take(6);
        Pager(c,111,ref historyOffset,j.History.Count,6);
        float y=j.History.Count>6?171:113;
        if(j.History.Count==0){c.Text("No transactions yet.",4,y+18,20,c.Width-12,Silver);y+=53;}
        foreach(var r in receipts)
        {
            c.Fill(0,y,c.Width,124,Panel,11);
            c.Text($"{db.Name(r.Item)}   ×{r.Requested}",15,y+23,20,c.Width-220,Ink,true);
            c.Text(r.Status,c.Width-196,y+23,18,181,r.Status=="Completed"?Mint:Gold,align:1);
            c.Text($"{r.At.ToLocalTime():MMM d, HH:mm}   ·   {r.Earned-r.Spent:+#;-#;0} {db.Name(r.Currency)}   ·   {r.Id.ToString("N")[..8]}",15,y+59,18,c.Width-30,Silver);
            c.Text(r.Message,15,y+95,17,c.Width-(r.Review?222:30),Silver);
            if(r.Review&&c.Button(r.Id.ToString(),review==r.Id?"I checked my bags":"Review",c.Width-196,y+77,183,36,color:Gold))
            {
                if(review!=r.Id)review=r.Id;
                else {r.Review=false;review=default;Changed("Block removed. Check purchased totals before running again.");}
            }
            y+=136;
        }
        End(c,y);
    }
    private void Options(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Spending settings","Workshop material orders need separate permission and budgets.");
        int slots=j.FreeSlots,percent=j.CapWarning;
        Field(c,112,"Keep free slots",()=>{if(ImGui.SliderInt("##slots",ref slots,0,139)){j.FreeSlots=slots;Changed();}});
        Field(c,177,"Cap warning",()=>{if(ImGui.SliderInt("##percent",ref percent,1,100,"%d%%")){j.CapWarning=percent;Changed();}});
        if(c.Button("pins",j.Overlay?"Hide tracker":"Show tracker",14,252,180,43)){j.Overlay=!j.Overlay;Changed();}
        if(c.Button("refresh","Refresh balances",212,252,214,43)){nextRead=nextUnlock=0;scan=0;}
        c.Text("Use /sexchange stop to halt a list. Cancel outstanding game prompts separately.",11,350,18,c.Width-23,Gold);
        c.Text("Purchase confirmation",15,414,21,c.Width-244,Ink,true);
        if(c.Button("each",j.ReviewEach?"Each purchase":"Approve list",c.Width-205,393,192,42,color:j.ReviewEach?Mint:Gold))
        {j.ReviewEach=!j.ReviewEach;listPrompt=0;Changed();}
        c.Text("Workshop automation requires a live order and explicit list approval for scrip spending.",14,474,18,c.Width-30,Silver);
        c.Text(ivl?"Item Vendor Location handles item menus, highlights and tooltips.":"Show Sentinel in supported item menus or add a vendor tooltip.",14,518,18,c.Width-30,Silver);
        if(!ivl)
        {
            if(c.Button("context",j.ContextVendors?"Menus on":"Menus off",14,550,192,43,color:j.ContextVendors?Mint:Silver))
            {j.ContextVendors=!j.ContextVendors;Changed();}
            if(c.Button("tooltips",j.VendorTooltips?"Tooltips on":"Tooltips off",222,550,192,43,color:j.VendorTooltips?Mint:Silver))
            {j.VendorTooltips=!j.VendorTooltips;Changed();}
        }
        End(c,ivl?548:607);
    }
    private long peersAt;
    private (string Id,string State,bool Yes,string Text)[] peers=[];
    private void Plugins(ObsidianCanvas c)
    {
        Heading(c,"Plugins","All integrations are optional. Item data and balances come from the game.");
        if(Environment.TickCount64>=peersAt)
        {
            peersAt=Environment.TickCount64+2500;
            string[] ids=["SentinelWorkshop","SentinelGlamour","SentinelGoals","SentinelAtlas","SentinelFarms","SentinelInventory"];
            peers=ids.Select(id=>
            {
                try
                {
                    var p=pi?.InstalledPlugins.FirstOrDefault(x=>x.InternalName==id);
                    var ok=p?.IsLoaded==true;
                    var summary=ok?pi?.GetIpcSubscriber<string>($"Sentinel.{id}.Summary.v1")?.InvokeFunc():"";
                    return (id,ok?"Loaded":p==null?"Missing":"Disabled",ok,summary??"");
                }
                catch{return(id,"Unavailable",false,"");}
            }).ToArray();
        }
        c.Cursor(0,109);
        SentinelCore.Navigation.MtrDependency.Draw(pi,c.Scale,
            "Workshop uses MappingTheRealm for automatic travel. Manual teleports use Lifestream after confirmation.");
        foreach(var p in peers)SentinelStatusCard.DrawPlugin(p.Id,p.Id.Replace("Sentinel","Sentinel "),p.State,p.Yes,false,scale:c.Scale,description:Clean(p.Text,130));
        End(c,(ImGui.GetCursorScreenPos().Y-c.Origin.Y)/c.Scale+12);
    }
}
