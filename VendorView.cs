using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelExchange;

internal sealed partial class Feature
{
    private string vendorTerm="";
    private bool reverse,permanent,openAccess,affordableOnly,truncatedMatches;
    private int vendorPage;
    private long rankAt;
    private Source[] matches=[];
    private void ResetSources()
    {
        reverse=permanent=openAccess=affordableOnly=truncatedMatches=false;
        vendorTerm="";
        rankAt=vendorPage=0;
        approval=null;
        matches=[];
        supplementItem=supplementNpc=0;
        supplement=[];
    }
    private void FindSources()
    {
        var term=vendorTerm.Trim().TrimStart('#');
        uint.TryParse(term,out var id);
        Supplement(reverse?0:id,reverse?id:0);
        if(term.Length==0){matches=[];truncatedMatches=false;return;}
        bool MatchSeller(Seller n)=>id==0?Contains(n.Name,term):n.Npc==id;
        IEnumerable<Offer> offers;
        if(reverse)
        {
            var shops=db.Sellers.Where(k=>k.Value.Any(MatchSeller)).Select(k=>k.Key).ToHashSet();
            offers=db.Offers.Where(o=>shops.Contains(o.Shop));
        }
        else offers=id>0?db.ByItem.GetValueOrDefault(id)??[]:db.Offers.Where(o=>Contains(db.Name(o.Item),term));
        var first=offers.Take(501).ToArray();
        truncatedMatches=first.Length>500;
        matches=Rank(first.Take(500)).Where(x=>(!reverse || MatchSeller(x.Seller)) &&
            (!permanent || x.Seller.Fixed && !x.Seasonal) && (!affordableOnly || x.Affordable>0) &&
            (!openAccess || x.Offer.Gate.Length==0 && x.Seller.Fixed && x.Affordable.HasValue)).ToArray();
    }
    private void Vendors(ObsidianCanvas c,Journal j)
    {
        Heading(c,"Find vendors","Search is read-only. Confirm travel separately. Select Details to inspect an offer.",162);
        if(c.Button("reset","Reset",c.Width-135,10,126,43))ResetSources();
        const float bar=210;
        void ResetPage(){vendorPage=0;rankAt=0;approval=null;}
        if(Search(c,105,reverse?"NPC name or ID":"Item name or ID",ref vendorTerm,bar))ResetPage();
        if(c.Button("reverse",reverse?"NPC stock":"Item search",c.Width-bar+3,105,bar-10,40,color:Mint))
        { reverse=!reverse;ResetPage(); }
        float width=(c.Width-24)/3;
        void Toggle(int index,string label,ref bool value)
        {
            if(c.Button("mode"+index,label,(width+10)*index+3,160,width,40,color:value?Mint:Silver))
            {value=!value;ResetPage();}
        }
        Toggle(0,permanent?"Fixed only":"All locations",ref permanent);
        Toggle(1,openAccess?"No known gates":"All requirements",ref openAccess);
        Toggle(2,affordableOnly?"Affordable":"All prices",ref affordableOnly);
        long now=Environment.TickCount64;
        if(now>=rankAt)
        {
            FindSources();
            rankAt=now+3000;
        }
        float y=222;
        if(supplement.Length>0)
        {
            foreach(var hint in supplement){c.Text(hint,6,y+16,18,c.Width-16,Silver);y+=31;}
            if(supplementItem!=0)
            {
                if(c.Button("ivl","Open Item Vendor Location",4,y,320,40))OpenIvl(supplementItem);
                y+=52;
            }
        }
        if(vendorTerm.Trim().Length==0)
        {
            c.Text("Right-click an item or enter its name here. Use Item search to switch to NPC stock.",5,y+20,20,c.Width-12,Silver);
            End(c,y+62);return;
        }
        string limit=truncatedMatches?" · first 500 offers, narrow the search":"";
        c.Text(matches.Length==0?"No matching sources. Check filters and spelling.":$"{matches.Length:N0} sources{limit} · check access at the shop.",4,y+18,18,c.Width-10,Silver);
        y+=48;
        Pager(c,y,ref vendorPage,matches.Length,4);
        if(matches.Length>4)y+=57;
        foreach(var hit in matches.Skip(vendorPage).Take(4))
        {
            var o=hit.Offer;
            var n=hit.Seller;
            string comparison=Comparison(o);
            float height=380+o.Prices.Length*31+(comparison.Length==0?0:31);
            var b=c.At(0,y,c.Width,height);
            ImGui.PushID(o.Key+"@"+n.Npc+"@"+n.Map+"@"+n.X+"@"+n.Y);
            try
            {
                b.Fill(0,0,b.Width,height,Panel,12);
                b.Edge(0,0,b.Width,height,Rule,12);
                Icon(b,o.Item,14,40,46);
                b.Text($"{db.Name(o.Item)}{(o.Hq?" HQ":"")} × {o.Yield} · #{o.Item}",76,26,22,b.Width-236,Ink,true);
                b.Text($"{n.Name}   ·   NPC #{n.Npc}",76,56,18,b.Width-236,Silver);
                if(b.Button("details","Details",b.Width-153,15,139,42,color:Mint))
                {Select(o);place=Math.Max(0,db.Sellers.GetValueOrDefault(o.Shop)?.IndexOf(n)??0);}
                float at=91;
                void Text(string label,uint color=Silver)
                {b.Text(label,16,at,18,b.Width-32,color);at+=31;}
                var section=db.Menus.GetValueOrDefault(o.Shop);
                Text((section!=null?section+" › ":"")+o.Store+$"  ·  Shop #{o.Shop}",Ink);
                Text(n.Fixed?$"{n.Zone} · Map {n.Map} · X {n.X:F1} Y {n.Y:F1} · {n.Region}":
                    n.Housing?"Player housing":n.Npc>0?"No verified fixed location":"Location unknown");
                string travel=hit.Local?$"{hit.Distance:N0} y away":n.Travel!=""?$"{n.Travel} · {(hit.Fare.HasValue?$"{hit.Fare:N0} gil":"fare unknown")}":"Aetheryte unknown";
                Text(travel+(hit.Shared>0?$" · {hit.Shared} list items here":""));
                Text(o.Gate.Length>0?o.Gate:"No known gate · availability unverified",o.Gate.Length>0?Gold:Silver);
                foreach(var p in o.Prices)
                {
                    var have=Amount(p);
                    Text($"{p.Cost:N0} {CostName(p)} · "+(p.Rating==0 && have!=null?
                        $"{have:N0} held · {Math.Max(0,p.Cost-have.Value):N0} short":"Check in game"),have>=p.Cost?Mint:Gold);
                }
                Text((o.Prices.Length==0?"Unknown price":"Affordable quantity · "+(hit.Affordable?.ToString("N0")??"Unknown"))+
                    $"   ·   {(stock.Ready?stock.Held(o.Item).ToString("N0"):"Unknown")} in bags");
                if(comparison.Length!=0)Text(comparison);
                var w=(b.Width-54)/4;
                bool Button(int i,string label,float row=0)=>b.Button("action"+i+"-"+row,label,15+(w+8)*i,at+row,w,42);
                if(n.Fixed)
                {
                    if(Button(0,"Map"))Locate(n,false);
                    if(Button(1,"Flag"))Locate(n,true);
                    if(Button(2,"Copy"))
                    {
                        ImGui.SetClipboardText($"{db.Name(o.Item)} · {n.Name} · {o.Store} · {n.Zone} (X {n.X:F1}, Y {n.Y:F1})");
                        Tell("Location copied for sharing.");
                    }
                    if(n.Fixed && n.Territory!=client?.TerritoryType && n.Teleport!=0 &&
                        Button(3,approval?.Matches(n,client?.TerritoryType??0,objects?.LocalPlayer?.CurrentWorld.RowId??0,hit.Fare,now)==true?"Confirm":"Teleport"))Travel(n);
                }
                if(o.Simple && Button(0,"Add to list",51))
                {
                    j.Current.Lines.Add(new Entry{Offer=o.Key,Quantity=o.Yield,Limit=o.Prices[0].Cost});
                    Changed("One bundle added. Review quantity and budget in Shopping lists.");
                    rankAt=0;
                }
                if(Button(1,"Workshop",51))Link("Workshop",o.Item);
                if(n.Npc>0 && Button(2,"NPC stock",51))
                {reverse=true;vendorTerm=n.Npc.ToString();ResetPage();}
                if(ivl && Button(3,"IVL",51))OpenIvl(o.Item);
                if(!ivl && n.Fixed && Button(3,markNpc==n.Npc&&markItem==o.Item&&now<markUntil?"Clear":"Highlight",51))
                {
                    if(markNpc==n.Npc && markItem==o.Item && now<markUntil)markNpc=0;
                    else {markNpc=n.Npc;markItem=o.Item;markShop=o.Shop;markUntil=now+180000;}
                }
            }
            finally{ImGui.PopID();}
            y+=height+14;
        }
        End(c,y);
    }
}
