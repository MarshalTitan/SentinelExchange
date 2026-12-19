namespace SentinelExchange;

// Synthetic values only. This source is compiled into the test harness, never the plugin.
internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var now = new DateTimeOffset(2026,12,19,19,0,0,TimeSpan.Zero);
        var f = new Feature(settings,()=>{}) {Clock=()=>now};
        var db=new Catalog();
        var s=new Snapshot {Ready=true,Free=9};
        void Good(uint id,string name,int stack=999, Group group=Group.Other,uint action=0)
            =>db.Goods.Add(id,new(id,name,0,group.ToString(),group,stack,false,action));
        Good(1,"Gil");Good(28,"Allagan Tomestone of Poetics");Good(33913,"Purple Crafters’ Scrip");Good(41785,"Orange Gatherers’ Scrip");
        Good(800,"Trial Totem");Good(801,"Sack of Nuts");Good(802,"Bicolor Gemstone");Good(803,"Trophy Crystal");
        Good(804,"Rarefied Goldsmith’s Ring");Good(805,"Rarefied Mineral");Good(806,"Rarefied Tea");
        Good(900,"Wind-up Adventurer",1,Group.Minions,853);Good(901,"Stonefly Larva",999,Group.Bait);
        Good(902,"Island Chocobo Barding",1,Group.Bardings,2000);Good(903,"Journey’s End Orchestrion Roll",1,Group.Rolls,2000);
        Good(904,"Luminous Crystal",999,Group.Materials);Good(905,"Heavens’ Eye Materia",999,Group.Materia);
        Good(906,"Clockwork Mount",1,Group.Mounts,1322);Good(907,"Collector’s Jacket",1,Group.Equipment);
        Good(908,"Highland Whistle",1,Group.Mounts,1322);Good(909,"Battlecraft Materia",999,Group.Materia);
        db.Scrips=[33913,41785];
        db.Offers=[
            new(900,1,4,"Scrip exchange",[new(33913,500)]),
            new(901,1,3,"Tackle trader",[new(1,10)],Gil:true),
            new(902,1,2,"Hunt exchange",[new(801,500)]),
            new(903,1,2,"Gemstone trader",[new(802,300)]),
            new(904,1,4,"Scrip exchange",[new(33913,20)]),
            new(905,5,4,"Scrip exchange",[new(41785,50)]),
            new(906,1,9,"Totem exchange",[new(800,99)]),
            new(907,1,6,"Equipment exchange",[new(28,500),new(800,2)]),
            new(908,1,8,"Wolves’ Den",[new(803,1000)]),
            new(909,1,4,"Scrip exchange",[new(41785,150)])
        ];
        db.Sellers[4]=[new(32,"Scrip Exchange","Old Sharlayan",962,212,12.1f,15.4f,default,"Old Sharlayan","Endwalker")];
        db.Appraisals=[
            new(804,33913,22,50,100,150,75,100,150,""),
            new(805,41785,22,500,700,900,60,100,180,""),
            new(806,33913,22,50,100,150,50,85,100,"")];
        db.Index();
        s.Wallet=new(){{1,5263372},{28,1946},{33913,3750},{41785,2850},{800,91},{801,1340},{802,937},{803,680}};
        s.Caps=new(){{1,999999999},{28,2000},{33913,4000},{41785,4000},{801,4000},{802,1500},{803,20000}};
        s.Bags=new(){{804,1},{805,1},{806,1},{901,12}};
        s.Ratings=new(){{804,[193]},{805,[710]},{806,[164]}};
        f.SelectCharacter(1);
        f.Fixture(db,s);
        f.owned[900]=false;f.owned[902]=false;f.owned[903]=false;f.owned[906]=true;f.owned[908]=false;
        var j=f.Book!;
        j.Current.Label="Production supplies";j.Wishlist=[900,903,907];
        foreach(var o in db.Offers.Where(x=>x.Item>=900 && x.Item<=903).OrderBy(x=>x.Item)) j.Current.Lines.Add(new(){Offer=o.Key,Quantity=o.Item==901?50:1,Limit=500});
        for(int i=0;i<4;i++)
        {
            var r=new Receipt{Id=Guid.NewGuid(),Status="Completed",Message="Verified exact item and currency changes.",Item=(uint)(904+i),Quantity=1,Requested=1,Spent=150,Currency=33913,At=now.AddMinutes(-10*i)};
            j.History.Add(r.Id,r);
        }
        return f;
    }
}
