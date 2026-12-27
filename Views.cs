using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using System.Numerics;
using static SentinelCore.UI.Obsidian;

namespace SentinelExchange;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages {get;}=[
        new(0,"Wallet",ObsidianIcon.Grid), new(1,"Rewards",ObsidianIcon.Star), new(2,"Shopping lists",ObsidianIcon.Bag),
        new(3,"Appraisals",ObsidianIcon.BagCheck), new(4,"History",ObsidianIcon.History),
        new(5,"Plugins",ObsidianIcon.Layers,true),new(6,"Settings",ObsidianIcon.Tune),
        new(7,"Planner",ObsidianIcon.Calendar),new(8,"Find vendors",ObsidianIcon.Target)
    ];
    private static readonly string[] Groups=["All categories","Mounts","Minions","Hairstyles","Emotes","Orchestrion rolls","Triple Triad","Bardings","Fashion accessories","Facewear","Equipment","Housing","Materials","Bait","Materia","Framer’s kits","Other"];
    private static readonly string[] Filters=["All rewards","Missing unlocks","Unlocked or held","Affordable now","Almost affordable","Wishlist","Missing and affordable"];
    private int offset, walletOffset, appraisalOffset,historyOffset,lineOffset,filter,group,place,qty=1,which;
    private uint currency, focus;
    private string search="",wallet="",appraisal="";
    private bool showAll, haveOnly=true;
    private Offer? detail;
    private Entry? edit;
    private Offer[] results=[];
    private uint[] wallets=[];
    private Appraisal[] tiers=[];
    private Offer[] picks=[];
    private long calcAt;
    private int listPrompt;
    private Entry? remove;
    private Guid review;
    private void Fresh()
    {
        stock=new();owned.Clear();scan=0;
        compareId=budgetId=0;budgetAt=0;forecastOffset=goalOffset=0;resetSpend=false;comparison=currencySearch="";recent.Clear();
        nextSummary=0;publishedBalance=false;
        overlayFirst=true;overlayRefreshAt=nextRead=nextUnlock=0;dirty=true;
        detail=null;edit=remove=null;review=Guid.Empty;listPrompt=offset=historyOffset=lineOffset=place=walletOffset=appraisalOffset=0;
        search=wallet=appraisal="";currency=focus=0;filter=group=0;showAll=false;haveOnly=true;results=[];picks=[];tiers=[];wallets=[];
    }
    internal string Describe(Journal j)
    {
        var left = j.Current.Lines.Count;
        string shopping = $"List {Math.Clamp(j.Selected, 0, j.Lists.Count - 1) + 1}/{j.Lists.Count} · {left} {(left == 1 ? "entry" : "entries")} · {j.Wishlist.Count} saved";
        if (inFlight is { } ticket)
            shopping = $"{Clean(ticket.Status, 16)} · {Clean(db.Name(ticket.Item), 24)} · {left} list rows";

        long age = Environment.TickCount64 - stock.SampledAt;
        if (!stock.Ready || age is < 0 or > 5000)
            return "Balances unavailable\n" + shopping;
        // Prefer the amount needed for the transaction and selected list.
        // Ignore nonfungible offers and keep missing balances distinct from zero.
        uint first = 0, second = 0;
        void Include(uint id)
        {
            if (id == 0 || id == first || second != 0 || Funds(id) is not >= 0) return;
            if (first == 0) first = id;
            else second = id;
        }
        if (inFlight != null) Include(inFlight.Currency);
        if (currency != 0) Include(currency);
        foreach (var entry in j.Current.Lines)
        {
            if (second != 0) break;
            if (!entry.Enabled || !db.ByKey.TryGetValue(entry.Offer, out var offer) ||
                entry.Left(stock.Held(offer.Item)) == 0) continue;
            foreach (var price in offer.Prices)
                if (!price.Hq && price.Rating == 0) Include(price.Item);
        }
        Include(1);
        Include(28);
        string AmountFor(uint id) => $"{Clean(db.Name(id), 23)} {stock.Wallet[id]:N0}";
        string line = first == 0 ? "Balances unavailable" : AmountFor(first);
        if (second != 0) line += " · " + AmountFor(second);
        return line + "\n" + shopping;
    }

    public bool Command(string args)
    {
        var input=args.Trim().ToLowerInvariant();
        if(input=="stop"){StopPending("Stopped by player. Check any open purchase prompt.");return true;}
        if(input=="overlay"&&Book is {} j){j.Overlay=!j.Overlay;Changed();return true;}
        if(input=="vendors" || input.StartsWith("vendors "))
        {
            ResetSources();
            vendorTerm=Clean(input.Length>8?input[8..]:"");
            settings.Page=8;
            SaveSoon();return false;
        }
        if(input.StartsWith("item ")&&uint.TryParse(input[5..],out var id))Browse(item:id);
        else settings.Page=input switch{"rewards"=>1,"list" or "review"=>2,"appraisals"=>3,"history"=>4,"plugins"=>5,"planner"=>7,"settings"=>6,_=>0};
        SaveSoon();return false;
    }

    private void Browse(uint tender=0,uint item=0,int view=0)
    {
        settings.Page=1;currency=tender;focus=item;filter=view;
        group=offset=place=0;detail=null;search="";dirty=true;SaveSoon();
    }
    private void Select(Offer o)
    {
        detail=o;which=place=0;qty=o.Yield;settings.Page=1;SaveSoon();
    }
    private void Icon(ObsidianCanvas c,uint id,float x,float y,float size=46)
    {
        if (db.Goods.TryGetValue(id, out var good) && good.Icon != 0 && gameIcons != null)
        {
            c.Cursor(x, y - size / 2);
            gameIcons.Draw(GameIconKind.Item, id, new Vector2(size * c.Scale));
            if(ImGui.BeginPopupContextItem("##vendor"+id))
            {
                if(ImGui.Selectable("Sentinel · Find Vendors"))
                {
                    ResetSources();vendorTerm=id.ToString();settings.Page=8;SaveSoon();
                }
                ImGui.EndPopup();
            }
            if(ImGui.IsItemHovered())
            {
                var offers=db.ByItem.GetValueOrDefault(id)??[];
                ItemInspector.Tooltip(gameIcons,new(id,good.Name,good.Category,stock.Ready?stock.Nq.GetValueOrDefault(id):-1,
                    stock.Ready?stock.Hq.GetValueOrDefault(id):-1,Vendors:string.Join(" · ",offers.Select(o=>o.Store).Distinct().Take(3)),
                    Costs:string.Join(" · ",CurrencyPlan.Ranked(offers,1).Take(3).Select(PriceText))));
            }
            return;
        }
        c.Fill(x,y-size/2,size,size,Panel,8);c.Edge(x,y-size/2,size,size,Rule,8);
        c.Icon(ObsidianIcon.Star,x+size/2,y,size*.57f,Gold);
    }
    private string Label(uint id)=>Ownership(id) switch
    {
        true=>"Unlocked",false=>stock.Held(id)>0?"Held · locked":"Not unlocked",
        null=>!stock.Ready?"Unknown":stock.Held(id)>0?$"Held ×{stock.Held(id)}":
            db.Goods[id].Group is Group.Mounts or Group.Minions or Group.Bardings or Group.Emotes or Group.Accessories or Group.Facewear or Group.Hairstyles or Group.Cards or Group.Rolls or Group.Frames?"Unknown":"Not in bags"
    };
    private bool High(uint i,Journal j)=>Cap(i) is >0 && 100L*Funds(i)>=(long)j.CapWarning*Cap(i);
    private static bool Contains(string text,string term)=>text.Contains(term,StringComparison.CurrentCultureIgnoreCase);
    private void Filter(Journal j)
    {
        bool Match(Offer o)
        {
            if(focus!=0&&o.Item!=focus || currency!=0&&!o.Prices.Any(x=>x.Item==currency) ||
                group!=0 && (int)db.Goods[o.Item].Group!=group)return false;
            if(search.Length>0&&!Contains(db.Name(o.Item),search)&&!Contains(o.Store,search)&&
                !(db.Sellers.TryGetValue(o.Shop,out var ss)&&ss.Any(n=>Contains(n.Name,search)||Contains(n.Zone,search))))return false;
            return filter switch
            {
                1=>Ownership(o.Item)==false,
                2=>Ownership(o.Item)==true||stock.Ready&&stock.Held(o.Item)>0,
                3=>stock.Ready&&o.Affordable(stock.Wallet,stock.Hq)==true,
                4=>stock.Ready&&o.Affordable(stock.Wallet,stock.Hq)==false&&o.Prices.All(p=>Amount(p)*10L>=p.Cost*8L),
                5=>j.Wishlist.Contains(o.Item),
                6=>stock.Ready&&Ownership(o.Item)==false&&stock.Held(o.Item)==0&&o.Affordable(stock.Wallet,stock.Hq)==true,_=>true
            };
        }
        wallets=db.Currencies.Where(i=>(showAll||Funds(i)>0)&&Contains(db.Name(i),wallet))
            .OrderByDescending(i=>High(i,j)).ThenByDescending(i=>Funds(i)).ToArray();
        tiers=db.Appraisals.Where(a=>(!haveOnly||stock.Ratings.ContainsKey(a.Item))&&Contains(db.Name(a.Item),appraisal)).ToArray();
        results=db.Offers.Where(Match).ToArray();
        picks=stock.Ready?db.Offers.Where(o=>Ownership(o.Item)==false&&stock.Held(o.Item)==0&&o.Affordable(stock.Wallet,stock.Hq)==true)
            .OrderByDescending(o=>o.Prices.Any(p=>High(p.Item,j))).ThenByDescending(o=>j.Wishlist.Contains(o.Item)).DistinctBy(o=>o.Item).Take(3).ToArray():[];
        dirty=false;
    }
    private void Page(int page,ObsidianCanvas c,Journal j)
    {
        long now=Environment.TickCount64;
        wantedUntil=now+2000;
        if(!loaded&&page is not (4 or 5 or 6))
        {
            Heading(c,"Exchange",failed?"Game data unavailable. Reload Exchange after updating Dalamud.":"Reading game shop data. Sign in outside PvP to scan.");
            if(failed&&c.Button("retry","Try again",4,116,155,42)){failed=false;load=null;}
            End(c,177);return;
        }
        if(loaded&&dirty && now>=calcAt){Filter(j);calcAt=now+100;}
        if((inFlight!=null||auto)&&page!=2)
        {
            c.Text(inFlight?.Status??"Shopping",8,24,21,c.Width-296,Gold,true);
            if(c.Button("review","Review",c.Width-269,2,130,41))settings.Page=2;
            if(c.Button("stop","Stop",c.Width-131,2,128,41,color:Danger))StopPending("Stopped by player.");
            c=c.At(0,58,c.Width,c.Height-58);
        }
        if(page!=2)listPrompt=0;
        switch(page)
        {
            case 1:if(detail==null)BrowsePage(c,j);else Details(c,j,detail);break;
            case 2:Shopping(c,j);break;
            case 3:Appraisers(c,j);break;
            case 4:History(c,j);break;
            case 5:Plugins(c);break;
            case 6:Options(c,j);break;
            case 7:Planner(c,j);break;
            case 8:Vendors(c,j);break;
            default:Wallet(c,j);break;
        }
    }
    private static bool Search(ObsidianCanvas c,float y,string hint,ref string term,float reserve=0)
    {
        c.Cursor(4,y);ImGui.SetNextItemWidth((c.Width-reserve-9)*c.Scale);
        return ImGui.InputTextWithHint("##filter",hint,ref term,80);
    }
    private void Wallet(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Currency wallet",stock.Ready?"Based on current balances. Check vendor access and any prerequisites in game.":"Waiting for inventory and currency readings.",190);
        if(c.Button("overlay",j.Overlay?"Hide tracker":"Show tracker",c.Width-183,9,180,44,ObsidianIcon.List,j.Overlay?Mint:Silver)){j.Overlay=!j.Overlay;Changed();}
        Metric(c,106,0,"Currencies held",stock.Ready?stock.Wallet.Count(x=>x.Value>0).ToString():"—");
        Metric(c,106,1,"Near cap",stock.Ready?stock.Caps.Keys.Count(i=>High(i,j)).ToString():"—",Gold);
        Metric(c,106,2,"Wishlist",j.Wishlist.Count.ToString(),Ink);
        float y=231;
        var b=Card(c,y,86+Math.Max(1,picks.Length)*72,"Affordable unlocks",ObsidianIcon.Star);
        if(b.Button("claim","View all",b.Width-136,10,120,38,color:Mint))Browse(view:6);
        float at=102;
        if(picks.Length==0)b.Text("No confirmed matches yet. Check the Rewards browser.",20,105,20,b.Width-40,Silver);
        foreach(var o in picks){OfferRow(b,o,at,"best");at+=72;}
        y+=b.Height+16;
        if(Search(c,y,"Search currencies and tokens",ref wallet,186)){dirty=true;walletOffset=0;}
        if(c.Button("zeros",showAll?"Held only":"Include zero",c.Width-176,y,174,40)){showAll=!showAll;walletOffset=0;dirty=true;}
        y+=56;
        Pager(c,y,ref walletOffset,wallets.Length,6);if(wallets.Length>6)y+=54;
        foreach(var id in wallets.Skip(walletOffset).Take(6))
        {
            var warning=High(id,j);
            var cap=Cap(id);var funds=Funds(id);
            c.Fill(0,y,c.Width,64,Panel,10);Icon(c,id,13,y+32,40);
            c.Text(db.Name(id),65,y+33,20,c.Width-386,Ink,true);
            c.Text((funds?.ToString("N0")??"—")+(cap>0?$" / {cap:N0}":""),c.Width-316,y+31,19,174,warning?Gold:Mint,align:1);
            if(c.Button("cur"+id,"Rewards",c.Width-126,y+12,114,40))Browse(id);
            y+=71;
        }
        if(wallets.Length==0){c.Text("No matching balances.",10,y+18,20,c.Width-20,Silver);y+=43;}
        End(c,y);
    }
    private int? Amount(Price p)=>p.Hq?stock.Ready?stock.Hq.GetValueOrDefault(p.Item):null:Funds(p.Item);
    private string CostName(Price p)=>db.Name(p.Item)+(p.Hq?" HQ":"")+(p.Rating>0?$" · {p.Rating} rating":"");
    private string PriceText(Offer o)=>o.Prices.Length==0?"Price unavailable":string.Join(" + ",o.Prices.Select(p=>$"{p.Cost:N0} {CostName(p)}"));
    private void OfferRow(ObsidianCanvas c,Offer o,float y,string id)
    {
        var affordable=stock.Ready?o.Affordable(stock.Wallet,stock.Hq):null;
        Icon(c,o.Item,18,y);
        c.Text(db.Name(o.Item)+(o.Hq?" HQ":"")+(o.Yield>1?$" ×{o.Yield}":""),79,y-13,21,c.Width-273,Ink,true);
        c.Text(PriceText(o),79,y+15,18,c.Width-273,affordable==true?Mint:affordable==false?Gold:Muted);
        if(c.Button(id+o.Key,Label(o.Item),c.Width-183,y-20,166,40,color:Ownership(o.Item)==true?Mint:Silver))Select(o);
    }
    private void BrowsePage(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Reward browser",currency!=0?$"Pay with {db.Name(currency)}":focus>0?$"Item #{focus} · {db.Name(focus)}":"Search items, vendors and zones. Gold prices indicate a shortage.",135);
        if(c.Button("all","Reset",c.Width-125,7,123,43))Browse();
        if(Search(c,106,"Name, vendor or zone",ref search)){offset=0;dirty=true;}
        c.Cursor(4,157);ImGui.SetNextItemWidth((c.Width/2-13)*c.Scale);
        if(ImGui.Combo("##view",ref filter,Filters,Filters.Length)){offset=0;dirty=true;}
        c.Cursor(c.Width/2+5,157);ImGui.SetNextItemWidth((c.Width/2-11)*c.Scale);
        if(ImGui.Combo("##kind",ref group,Groups,Groups.Length)){offset=0;dirty=true;}
        var b=Card(c,218,87+Math.Max(1,Math.Min(7,results.Length-offset))*78,$"{results.Length:N0} offers",ObsidianIcon.Bag);
        float y=108;
        foreach(var o in results.Skip(offset).Take(7))
        {
            OfferRow(b,o,y,"reward");y+=78;
        }
        if(results.Length==0)b.Text("No matches for the current filters.",18,110,20,c.Width-36,Silver);
        Pager(c,b.Height+235,ref offset,results.Length,7);End(c,b.Height+296);
    }
    private void Details(ObsidianCanvas c,Journal j,Offer o)
    {
        var good=db.Goods[o.Item];var choices=db.ByItem[o.Item];
        Heading(c,good.Name,$"{good.Category}   ·   {Label(o.Item)}   ·   #{o.Item}"+(o.Patch>0?$"   ·   Patch {o.Patch/100.0:0.##}":""),142);
        if(c.Button("back","Back",c.Width-132,8,128,43)){detail=null;return;}
        var b=Card(c,107,210+o.Prices.Length*40,o.Store,ObsidianIcon.Bag);
        float y=96;
        foreach(var cost in o.Prices)
        {
            var current=Amount(cost);
            Line(b,y,$"{cost.Cost} {CostName(cost)}",current==null||cost.Rating!=0?"Check in game":
                $"{current:N0} held   ·   {Math.Max(0,cost.Cost-current.Value):N0} short",current>=cost.Cost?Mint:Gold);
            y+=40;
        }
        if(o.Prices.Length==0)b.Text("Check price in game",18,y,19,b.Width-36,Gold);
        b.Text(o.Gate.Length==0?"Check unlocks and availability at the vendor.":o.Gate,18,y+27,18,b.Width-36,Silver);
        if(choices.Length>1 && b.Button("alt","Next offer",18,y+56,158,41))
        {
            var next=choices[(Array.IndexOf(choices,o)+1)%choices.Length];
            Select(next);
        }
        if(b.Button("favorite",j.Wishlist.Contains(o.Item)?"Unsave":"Wishlist",b.Width-180,y+56,162,41,ObsidianIcon.Star,Gold))
        {if(!j.Wishlist.Add(o.Item))j.Wishlist.Remove(o.Item);Changed();}
        y=126+b.Height;
        var sellers=db.Sellers.GetValueOrDefault(o.Shop)??[];
        place=Math.Clamp(place,0,Math.Max(0,sellers.Count-1));
        var vendor=sellers.ElementAtOrDefault(place);
        b=Card(c,y,230,vendor?.Name??"Seller unavailable",ObsidianIcon.Target);
        b.Text(vendor is {Map:>0}?$"{vendor.Zone}   ·   X {vendor.X:F1}   Y {vendor.Y:F1}   ·   {vendor.Region}":"Location unverified",18,92,21,c.Width-36,Ink);
        b.Text(vendor?.Travel is {Length:>0}?$"Nearest aetheryte · {vendor.Travel}":$"Shop #{o.Shop}",18,129,19,c.Width-36,Silver);
        if(sellers.Count>1&&b.Button("change",$"Next · {place+1}/{sellers.Count}",18,166,165,42))place=(place+1)%sellers.Count;
        if(vendor is {Map:>0})
        {
            if(b.Button("map","Open map",b.Width-306,166,140,42))Locate(vendor,false);
            if(b.Button("flag","Set flag",b.Width-155,166,137,42))Locate(vendor,true);
        }
        y+=247;
        if(o.Simple)
        {
            Field(c,y,"Items wanted",()=>ImGui.InputInt("##qty",ref qty,o.Yield,10*o.Yield));
            qty=Math.Clamp(qty,1,99999);
            if(c.Button("save","Add to shopping list",4,y+56,251,46,ObsidianIcon.Plus,Mint))
            {
                if(qty%o.Yield!=0)Tell($"This offer sells bundles of {o.Yield}.");
                else
                {
                    var e=new Entry{Offer=o.Key,Quantity=qty,Limit=(int)Math.Min(int.MaxValue,(long)qty/o.Yield*o.Prices[0].Cost)};
                    j.Current.Lines.Add(e);edit=e;settings.Page=2;Changed("Saved. No purchase made.");
                }
            }
            c.Text($"Bundle ×{o.Yield}   ·   {stock.Held(o.Item)} in bags",272,y+79,18,c.Width-280,Silver);
            y+=121;
        }
        else {c.Text("Multiple costs, HQ and bundles with multiple rewards are for reference only.",5,y+18,18,c.Width-10,Gold);y+=56;}
        if(c.Button("cost","Compare acquisition costs",4,y,302,43))
        {budgetId=o.Prices.FirstOrDefault()?.Item??0; goalOffset=0; compareId=o.Item;settings.Page=7;}
        if(c.Button("morevendors","Find vendors",c.Width-200,y,195,43))
        {ResetSources();vendorTerm=o.Item.ToString();settings.Page=8;SaveSoon();}
        y+=55;
        float w=(c.Width-30)/4;
        var names=new[]{"Goals","Workshop","Glamour","Atlas"};
        for(int i=0;i<names.Length;i++)if(c.Button(names[i],names[i],(w+10)*i,y,w,41))Link(names[i],o.Item);
        y+=59;
        foreach(var token in o.Prices.Where(p=>p.Item>100&&!db.Tomes.Contains(p.Item)&&!db.Scrips.Contains(p.Item)).DistinctBy(p=>p.Item))
        {
            c.Text($"{db.Name(token.Item)}   ·   {token.Cost} per bundle",6,y+21,19,c.Width-322,Silver);
            if(c.Button("farm"+token.Item,"Copy ID and open Farms",c.Width-301,y,295,42))
            {
                ImGui.SetClipboardText(token.Item.ToString());
                Tell(commands?.ProcessCommand("/sfarms exchange")==true?
                    "Token ID copied. Paste it into your farm's exchange item field.":"Token ID copied. Farms is unavailable.");
            }
            y+=56;
        }
        End(c,y);
    }
    private void Link(string plugin,uint id)
    {
        try
        {
            bool ok=plugin=="Atlas"?pi?.GetIpcSubscriber<string,bool>("Sentinel.SentinelAtlas.Locate.v1").InvokeFunc(db.Name(id))==true:
                pi?.GetIpcSubscriber<uint,bool>($"Sentinel.Sentinel{plugin}.{(plugin=="Goals"?"TrackItem":"Lookup")}.v1").InvokeFunc(id)==true;
            if(ok)return;
        }
        catch { }
        Tell($"{plugin} has no match or is not available.");
    }
}
