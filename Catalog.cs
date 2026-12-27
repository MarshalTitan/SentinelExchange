using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Lumina.Excel.Sheets;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using System.Numerics;

namespace SentinelExchange;

internal enum Group { All, Mounts, Minions, Hairstyles, Emotes, Rolls, Cards, Bardings, Accessories, Facewear, Equipment, Housing, Materials, Bait, Materia, Frames, Other }
internal record Good(uint Id, string Name, uint Icon = 0, string Category = "", Group Group = Group.Other,
    int Stack = 1, bool Unique = false, uint Action = 0)
{
    internal static Group Classify(uint category, uint action, bool gear, string english)
    {
        if (action == 1322) return Group.Mounts;
        if (action == 853 || category == 81) return Group.Minions;
        if (action == 20086) return Group.Accessories;
        if (category == 86) return Group.Cards;
        if (category == 94) return Group.Rolls;
        if (category == 33) return Group.Bait;
        if (category == 58) return Group.Materia;
        if (category is 57 or >= 64 and <= 80 or 95) return Group.Housing;
        if (category is 45 or >= 47 and <= 56 or 59 or 60 or 83) return Group.Materials;
        if (gear || category == 112) return Group.Equipment;
        if (english.StartsWith("Modern Aesthetics", StringComparison.OrdinalIgnoreCase)) return Group.Hairstyles;
        if (english.StartsWith("Ballroom Etiquette", StringComparison.OrdinalIgnoreCase)) return Group.Emotes;
        if (english.Contains("Barding", StringComparison.OrdinalIgnoreCase)) return Group.Bardings;
        if (english.Contains("Framer's Kit", StringComparison.OrdinalIgnoreCase)) return Group.Frames;
        if (english.StartsWith("The Faces We Wear", StringComparison.OrdinalIgnoreCase)) return Group.Facewear;
        return Group.Other;
    }
}
internal record Seller(uint Npc, string Name, string Zone = "", uint Territory = 0, uint Map = 0,
    float X = 0, float Y = 0, Vector3 World = default, string Travel = "", string Region = "", uint Teleport = 0, bool Housing = false)
{
    public bool Fixed => Npc != 0 && !Housing && Map != 0 && Territory != 0 &&
        World != default && float.IsFinite(World.X) && float.IsFinite(World.Y) && float.IsFinite(World.Z);
}
internal record Price(uint Item, int Cost, int Rating = 0, bool Hq = false);
internal record Offer(uint Item, int Yield, uint Shop, string Store, Price[] Prices, string Gate = "",
    int Patch = 0, bool Gil = false, bool Hq = false, bool Bundle = false)
{
    public string Key => $"{Shop}/{Item}/{Yield}/{Hq}/" + string.Join("+", Prices.Select(x => $"{x.Item}.{x.Cost}.{x.Rating}.{x.Hq}"));
    public bool Simple => !Bundle && !Hq && Prices is [{ Cost: > 0, Item: > 0, Rating: 0, Hq:false }];
    public bool? Affordable(IReadOnlyDictionary<uint,int> amounts,IReadOnlyDictionary<uint,int>? hq=null)
    {
        if (Prices.Length == 0 || Prices.Any(p=>p.Item == 0 || p.Rating != 0 || (p.Hq?hq==null:!amounts.ContainsKey(p.Item)))) return null;
        return Prices.All(p => (p.Hq ? hq!.GetValueOrDefault(p.Item) : amounts[p.Item]) >= p.Cost);
    }
}
internal record Appraisal(uint Item, uint Currency, uint Shop, int Low, int Mid, int High, int First, int Second, int Third, string Gate)
{
    public int Reward(int rating) => rating < Low ? 0 : High > 0 && rating >= High ? Third : Mid > 0 && rating >= Mid ? Second : First;
    public int Max => Math.Max(First, Math.Max(Second, Third));
}

internal sealed class Catalog
{
    internal Dictionary<uint,Good> Goods = [];
    internal List<Offer> Offers = [];
    internal Dictionary<uint,List<Seller>> Sellers = [];
    internal Dictionary<(uint Npc,uint Shop),uint> Entrances = [];
    internal Dictionary<uint,string> Menus = [];
    internal List<Appraisal> Appraisals = [];
    internal Dictionary<uint,Offer[]> ByItem = [];
    internal Dictionary<string,Offer> ByKey = [];
    internal HashSet<uint> Tomes = [];
    internal HashSet<uint> Scrips = [];
    internal string CurrencyCategory="";
    internal Dictionary<uint,HashSet<uint>> Inclusion=[];
    internal uint[] Currencies = [];
    internal uint[] Rewards = [];
    internal string Name(uint id) => Goods.TryGetValue(id,out var g) ? g.Name : id == 0 ? "Unresolved currency" : $"Item #{id}";
    internal void Index()
    {
        Offers = Offers.DistinctBy(x=>x.Key).OrderBy(x=>Name(x.Item),StringComparer.CurrentCultureIgnoreCase).ToList();
        ByItem = Offers.GroupBy(o => o.Item).ToDictionary(x=>x.Key,x=>x.ToArray());
        ByKey = Offers.ToDictionary(o=>o.Key);
        Currencies = Offers.SelectMany(x=>x.Prices).Select(x=>x.Item).Concat(Appraisals.Select(x=>x.Currency))
            .Concat(Goods.Values.Where(g=>g.Id is 1 or 20 or 21 or 22 or 25 or 27 or 29 || Tomes.Contains(g.Id)).Select(g=>g.Id))
            .Where(i=>i!=0).Distinct().OrderBy(Name).ToArray();
        Rewards = ByItem.Keys.ToArray();
    }

    internal static uint Resolve(uint raw, byte type, Dictionary<uint,uint> tomes, Dictionary<uint,uint> special) =>
        type switch { 0 or 1 => raw, 2 => tomes.GetValueOrDefault(raw), 3 => special.GetValueOrDefault(raw), _ => 0 };

    // Excel sheets only on the worker. The game thread supplies a copy of the active currency mappings.
    internal static Catalog Build(IDataManager data, Dictionary<uint,uint> special, CancellationToken cancel)
    {
        var db = new Catalog();
        db.Scrips=special.Where(x=>x.Key is 2 or 4 or 6 or 7).Select(x=>x.Value).ToHashSet();
        db.CurrencyCategory=data.GetExcelSheet<ItemUICategory>().GetRowOrDefault(100)?.Name.ExtractText()??"Currency";
        var items = data.GetExcelSheet<Item>();
        var english = data.GetExcelSheet<Item>(Dalamud.Game.ClientLanguage.English);
        Good? Get(uint id)
        {
            if(id==0) return null;
            if(db.Goods.TryGetValue(id,out var found))return found;
            if(!items.TryGetRow(id,out var item))return null;
            var name=item.Name.ExtractText();
            if(string.IsNullOrWhiteSpace(name))return null;
            var action=item.ItemAction.ValueNullable?.Action.RowId ?? 0;
            var category=item.ItemUICategory;
            return db.Goods[id]=new(id,name,item.Icon,category.ValueNullable?.Name.ExtractText()??"",
                Good.Classify(category.RowId,action,item.EquipSlotCategory.RowId!=0,
                english.GetRowOrDefault(id)?.Name.ExtractText()??name), (int)Math.Clamp(item.StackSize,1,999999999),item.IsUnique,action);
        }
        var tomes = new Dictionary<uint,uint>();
        foreach(var entry in data.GetExcelSheet<TomestonesItem>())
            if(entry.Tomestones.RowId!=0 && Get(entry.Item.RowId)!=null)
                tomes[entry.Tomestones.RowId]=entry.Item.RowId;
        db.Tomes=tomes.Values.ToHashSet();
        foreach(uint id in new uint[]{1,20,21,22,25,27,29})Get(id);
        foreach(var id in special.Values)Get(id);
        var links = new Dictionary<uint,HashSet<uint>>();
        void Link(uint parent,uint child)
        {
            if(parent==0||child==0||parent==child)return;
            if(!links.TryGetValue(parent,out var set))links[parent]=set=[];
            set.Add(child);
        }
        var topics = new HashSet<uint>();
        foreach(var m in data.GetExcelSheet<TopicSelect>())
        {
            topics.Add(m.RowId);
            foreach(var x in m.Shop)Link(m.RowId,x.RowId);
        }
        foreach(var m in data.GetExcelSheet<PreHandler>())Link(m.RowId,m.Target.RowId);
        foreach(var m in data.GetExcelSheet<CustomTalk>())
        {
            Link(m.RowId,m.SpecialLinks.RowId);
            foreach(var arg in m.Script)
                if(arg.ScriptArg>65535 && arg.ScriptInstruction.ExtractText().Contains("SHOP",StringComparison.OrdinalIgnoreCase))
                    Link(m.RowId,arg.ScriptArg);
        }
        foreach(var m in data.GetExcelSheet<FateShop>())foreach(var x in m.SpecialShop)Link(m.RowId,x.RowId);
        foreach(var m in data.GetExcelSheet<InclusionShop>())
            foreach(var category in m.Category)
                if(category.RowId>0 && category.ValueNullable is {} cat && cat.InclusionShopSeries.ValueNullable is {} rows)
                    foreach(var r in rows)
                    {
                        Link(m.RowId,r.SpecialShop.RowId);
                        var section=cat.Name.ExtractText();
                        if(section.Length!=0)db.Menus.TryAdd(r.SpecialShop.RowId,section);
                        if(!db.Inclusion.TryGetValue(r.SpecialShop.RowId,out var shops))db.Inclusion[r.SpecialShop.RowId]=shops=[];
                        shops.Add(m.RowId);
                    }
        foreach(var shop in data.GetExcelSheet<SpecialShop>())
        {
            cancel.ThrowIfCancellationRequested();
            var name=shop.Name.ExtractText();
            if (name.Length==0) name=$"Exchange #{shop.RowId}";
            foreach(var entry in shop.Item)
            {
                var received=entry.ReceiveItems.Where(x=>x.Item.RowId>0&&x.ReceiveCount>0).ToArray();
                if(received.Length==0)continue;
                var costs=new List<Price>();
                foreach(var part in entry.ItemCosts)
                {
                    if(part.CurrencyCost==0)continue;
                    var id=Resolve(part.ItemCost.RowId,part.CostType,tomes,special);
                    costs.Add(new(Get(id)==null?0:id,checked((int)part.CurrencyCost),part.CollectabilityCost,part.CostType==1));
                }
                if(costs.Count==0)continue;
                var prices=costs.GroupBy(p=>new {p.Item,p.Rating,p.Hq}).Select(g=>new Price(g.Key.Item,g.Sum(p=>p.Cost),g.Key.Rating,g.Key.Hq)).ToArray();
                var gates=new List<string>();
                if(shop.Quest.RowId!=0)gates.Add(shop.Quest.ValueNullable?.Name.ExtractText()??"Quest required");
                if(entry.Quest.RowId!=0)gates.Add(entry.Quest.ValueNullable?.Name.ExtractText()??"Quest required");
                if(entry.AchievementUnlock.RowId!=0)gates.Add(entry.AchievementUnlock.ValueNullable?.Name.ExtractText()??"Achievement required");
                if(shop.RequiredContentFinderCondition.RowId!=0)gates.Add(shop.RequiredContentFinderCondition.ValueNullable?.Name.ExtractText()??"Duty required");
                if(shop.RequiredFestival.RowId!=0)gates.Add("Seasonal event");
                foreach(var reward in received)
                    if(Get(reward.Item.RowId) is {} item)
                        db.Offers.Add(new(item.Id,checked((int)reward.ReceiveCount),shop.RowId,name,prices,string.Join(" · ",gates),
                            entry.PatchNumber,Hq:reward.ReceiveHq,Bundle:received.Length>1));
            }
        }
        var stores=data.GetExcelSheet<GilShop>();
        foreach(var row in data.GetSubrowExcelSheet<GilShopItem>().Flatten())
        {
            cancel.ThrowIfCancellationRequested();
            if(Get(row.Item.RowId) is not {} item || !stores.TryGetRow(row.RowId,out var shop))continue;
            var title=shop.Name.ExtractText();
            var gates=new List<string>();
            foreach(var req in row.QuestRequired)if(req.RowId!=0)gates.Add(req.ValueNullable?.Name.ExtractText()??"Quest required");
            if(shop.Quest.RowId!=0)gates.Add(shop.Quest.ValueNullable?.Name.ExtractText()??"Quest required");
            if(row.AchievementRequired.RowId!=0)gates.Add("Achievement required");
            if(shop.FestivalId!=0)gates.Add("Seasonal event");
            if(row.StateRequired!=0)gates.Add("Vendor state required");
            int price=checked((int)row.Item.Value.PriceMid);
            db.Offers.Add(new(item.Id,1,shop.RowId,title.Length==0?"Gil vendor":title,
                price>0&&!row.IsHQ?[new(1,price)]:[],string.Join(" · ",gates),row.Patch,true,row.IsHQ));
        }
        foreach(var shop in data.GetExcelSheet<GCShop>())
            foreach(var category in data.GetExcelSheet<GCScripShopCategory>())
            {
                uint gc=shop.GrandCompany.RowId;
                if(gc is <1 or >3 || category.GrandCompany.RowId!=gc)continue;
                if(data.GetSubrowExcelSheet<GCScripShopItem>().GetRowOrDefault(category.RowId) is not {} rows)continue;
                foreach(var row in rows)
                    if(row.CostGCSeals>0 && Get(row.Item.RowId) is {} item)
                        db.Offers.Add(new(item.Id,1,shop.RowId,shop.GrandCompany.Value.Name.ExtractText(),
                            [new(gc+19,(int)row.CostGCSeals)],$"Company rank {row.RequiredGrandCompanyRank.RowId}"));
            }
        foreach(var shop in data.GetExcelSheet<CollectablesShop>())
        {
            if(shop.RewardType!=1)continue;
            foreach(var group in shop.ShopItems)
            {
                if(group.RowId==0 || group.ValueNullable is not {} rows)continue;
                foreach(var row in rows)
                {
                    if(row.CollectablesShopRewardScrip.ValueNullable is not {} pay ||
                        row.CollectablesShopRefine.ValueNullable is not {} tier || tier.LowCollectability==0 ||
                        !special.TryGetValue(pay.Currency,out var id)||Get(id)==null ||Get(row.Item.RowId) is not {} item)continue;
                    db.Appraisals.Add(new(item.Id,id,shop.RowId,tier.LowCollectability,tier.MidCollectability,tier.HighCollectability,
                        pay.LowReward,pay.MidReward,pay.HighReward,row.RequiredQuest.RowId==0?"":row.RequiredQuest.ValueNullable?.Name.ExtractText()??"Quest required"));
                }
            }
        }
        db.Index();
        var known=db.Offers.Select(o=>o.Shop).Concat(db.Appraisals.Select(a=>a.Shop)).ToHashSet();
        var routes=new Dictionary<uint,uint[]>();
        foreach(var npc in data.GetExcelSheet<ENpcBase>())
        {
            cancel.ThrowIfCancellationRequested();
            HashSet<uint>? found=null;
            void Add(uint id,int depth)
            {
                if(known.Contains(id))(found??=[]).Add(id);
                if(depth<5 && links.TryGetValue(id,out var more))foreach(var next in more)Add(next,depth+1);
            }
            foreach(var handler in npc.ENpcData)
            {
                var entry=handler.RowId;
                if(entry==0)continue;
                Add(entry,0);
                if(known.Contains(entry))db.Entrances[(npc.RowId,entry)]=entry;
                if(topics.Contains(entry) && links.TryGetValue(entry,out var submenu))
                    foreach(uint shop in submenu)
                        if(known.Contains(shop))db.Entrances.TryAdd((npc.RowId,shop),entry);
            }
            if(found!=null)routes[npc.RowId]=found.ToArray();
        }
        var travel=new List<(uint Map, Vector3 World, string Name,uint Id)>();
        var territories=new HashSet<uint>();
        foreach(var a in data.GetExcelSheet<Aetheryte>())
        {
            if(!a.IsAetheryte)continue;
            territories.Add(a.Territory.RowId);
            foreach(var level in a.Level)
                if(level.RowId>0 && level.ValueNullable is {} loc && loc.Map.RowId>0)
                    travel.Add((loc.Map.RowId,new(loc.X,loc.Y,loc.Z),a.PlaceName.ValueNullable?.Name.ExtractText()??"",a.RowId));
        }
        var residents=data.GetExcelSheet<ENpcResident>();
        var positioned=new HashSet<uint>();
        void Place(uint npc,TerritoryType t,Map map,Vector3 xyz)
        {
            if(map.RowId==0 || map.SizeFactor==0 || !routes.TryGetValue(npc,out var shops))return;
            var pos=MapUtil.WorldToMap(new Vector2(xyz.X,xyz.Z),map);
            var nearest=travel.Where(v=>v.Map==map.RowId).MinBy(v=>Vector3.DistanceSquared(v.World,xyz));
            var seller=new Seller(npc,residents.GetRowOrDefault(npc)?.Singular.ExtractText()??"Vendor",
                t.PlaceName.ValueNullable?.Name.ExtractText()??"",t.RowId,map.RowId,pos.X,pos.Y,xyz,
                nearest.Name??"",t.ExVersion.ValueNullable?.Name.ExtractText()??"",nearest.Id);
            foreach(var shop in shops)
            {
                if(!db.Sellers.TryGetValue(shop,out var list))db.Sellers[shop]=list=[];
                if(!list.Any(x=>x.Npc==npc && x.Territory==t.RowId && Vector3.DistanceSquared(x.World,xyz)<1))
                    list.Add(seller);
            }
            positioned.Add(npc);
        }
        foreach(var l in data.GetExcelSheet<Level>())
        {
            cancel.ThrowIfCancellationRequested();
            if(l.Type!=8 || !routes.ContainsKey(l.Object.RowId) || l.Territory.ValueNullable is not {} t)continue;
            if((l.Map.RowId!=0?l.Map.ValueNullable:t.Map.ValueNullable) is {} map)
                Place(l.Object.RowId,t,map,new(l.X,l.Y,l.Z));
        }
        // Some fixed merchants appear only in the event layer. Preserve explicit submap placements.
        foreach(var territory in data.GetExcelSheet<TerritoryType>())
        {
            cancel.ThrowIfCancellationRequested();
            if(!territories.Contains(territory.RowId) && territory.TerritoryIntendedUse.RowId!=14 &&
                territory.ContentFinderCondition.ValueNullable?.ContentType.RowId is not (26 or 29 or 16))continue;
            if(territory.Map.ValueNullable is not {} map)continue;
            var bg=territory.Bg.ExtractText();
            int split=bg.IndexOf("/level/",StringComparison.Ordinal);
            if(split<=0)continue;
            try
            {
                var file=data.GetFile<LgbFile>("bg/"+bg[..split]+"/level/planevent.lgb");
                if(file==null)continue;
                foreach(var layer in file.Layers)
                foreach(var entry in layer.InstanceObjects)
                {
                    if(entry.AssetType!=LayerEntryType.EventNPC)continue;
                    var npc=((LayerCommon.ENPCInstanceObject)entry.Object).ParentData.ParentData.BaseId;
                    if(!routes.ContainsKey(npc)||positioned.Contains(npc))continue;
                    var at=entry.Transform.Translation;
                    Place(npc,territory,map,new(at.X,at.Y,at.Z));
                }
            }
            catch(Exception ex) when(ex is not OperationCanceledException) { /* Missing optional layer. Keep sheet locations. */ }
        }
        var housing=data.GetSubrowExcelSheet<HousingEmploymentNpcList>().Flatten()
            .Select(x=>x.MaleENpcBase.RowId).ToHashSet();
        foreach(var (npc,shops) in routes)
            if(!positioned.Contains(npc) && residents.GetRowOrDefault(npc) is {} r)
                foreach(var shop in shops)
                {
                    if(!db.Sellers.TryGetValue(shop,out var list))db.Sellers[shop]=list=[];
                    list.Add(new(npc,r.Singular.ExtractText(),Housing:housing.Contains(npc)));
                }
        return db;
    }
}
