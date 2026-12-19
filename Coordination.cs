using Dalamud.Plugin;
using Newtonsoft.Json;
using SentinelCore;

namespace SentinelExchange;

internal sealed partial class Feature
{
    private readonly Stack<Action> releases=new();
    private readonly SentinelActivityLease lease=new("SentinelExchange");
    internal Receipt? inFlight;
    private bool auto;
    private long deadline, nextAutomatic;
    private uint autoShop;
    private readonly Queue<Guid> batch=[];
    private string pendingInfo="";
    private void Connect(IDalamudPluginInterface? game)
    {
        if(game==null)return;
        try
        {
            var orders=game.GetIpcProvider<string,string>("Sentinel.SentinelExchange.Order.v1");
            orders.RegisterFunc(payload=>Handle(payload));releases.Push(orders.UnregisterFunc);
            var lookup=game.GetIpcProvider<uint,bool>("Sentinel.SentinelExchange.Lookup.v1");
            lookup.RegisterFunc(id=>id>0 && Live && framework?.IsInFrameworkUpdateThread==true && commands?.ProcessCommand($"/sexchange item {id}")==true);
            releases.Push(lookup.UnregisterFunc);
        }
        catch { Tell("Optional IPC unavailable."); }
    }
    private void Disconnect()
    {
        stopping.Cancel();
        while(releases.TryPop(out var f))try{f();}catch{ }
        lease.Dispose();
    }

    private static string Json(object o)=>JsonConvert.SerializeObject(o);
    private static string Failure(string message,string id="",string status="Failed")=>Json(new {Status=status,Message=message,Id=Guid.TryParse(id,out var parsed)?parsed:Guid.Empty,Quantity=0,Spent=0,Earned=0});
    internal string Handle(string? payload)
    {
        if(payload is not {Length:>1 and <=2048} || Book is not {} j || disposed ||
            framework!=null && (!framework.IsInFrameworkUpdateThread||!Live))
            return Failure("Exchange needs the active character and framework thread.");
        try
        {
            var q=JsonConvert.DeserializeObject<Request>(payload,new JsonSerializerSettings{MaxDepth=4,TypeNameHandling=TypeNameHandling.None});
            if(q==null || q.Search?.Length>100 || q.Offset<0)return Failure("Invalid request.");
            wantedUntil=Environment.TickCount64+5000;
            bool mutating=q.Op is "buy" or "turnin" or "status" or "cancel";
            Guid key=default;
            if(mutating)
            {
                if(!Guid.TryParse(q.Id,out key)||key==Guid.Empty)return Failure("A unique transaction GUID is required.");
                if(j.History.TryGetValue(key,out var existing))
                {
                    if(!existing.Workshop)return Failure("Transaction not found.",q.Id);
                    if(q.Op=="cancel"&&existing==inFlight)StopPending("Cancelled by Workshop. Verify any outstanding in-game prompt.");
                    if(q.Op is "buy" or "turnin" && (existing.Item!=q.Item||existing.Currency!=q.Currency||existing.Shop!=q.Shop||
                        existing.TurnIn!=(q.Op=="turnin")||existing.Requested!=q.Quantity||existing.Limit!=q.Limit||existing.Reserve!=q.Reserve||existing.MinRating!=q.MinRating))
                        return Failure("Transaction ID already used for another request.",q.Id);
                    return Json(existing);
                }
                if(q.Op is "cancel" or "status")return Failure("Transaction not found.",q.Id);
            }
            if(!loaded||framework!=null&&!Ready)return Failure("Shop index or character data unavailable. Retry after loading.",q.Id);
            if(framework!=null&&q.Op=="search"&&!stock.Ready)stock=Capture();
            if(q.Op=="appraisals")
            {
                var rows=db.Appraisals.Where(a=>a.Item==q.Item).Select(a=>new
                    {a.Item,Name=db.Name(a.Item),a.Currency,a.Shop,a.Low,a.Mid,a.High,a.First,a.Second,a.Third}).ToArray();
                return Json(new{Status="Completed",Message="",Total=rows.Length,Rows=rows});
            }
            if(q.Op=="search")
            {
                var items=q.Item==0?(IEnumerable<Offer>)db.Offers:db.ByItem.GetValueOrDefault(q.Item)??[];
                var rows=new List<object>();
                int total=0;
                foreach(var o in items)
                {
                    if(!o.Simple||q.Currency>0&&q.Currency!=o.Prices[0].Item||q.Shop>0&&q.Shop!=o.Shop||
                       !string.IsNullOrWhiteSpace(q.Search)&&!db.Name(o.Item).Contains(q.Search,StringComparison.OrdinalIgnoreCase))continue;
                    Seller? vendor=null;
                    if(db.Sellers.TryGetValue(o.Shop,out var places))
                        vendor=q.Territory==0?places.FirstOrDefault():places.FirstOrDefault(x=>x.Territory==q.Territory);
                    if(q.Territory!=0 && vendor==null)continue;
                    if(total++<q.Offset||rows.Count==(q.Territory==0?30:512))continue;
                    var cur=o.Prices[0].Item;
                    rows.Add(new{o.Item,Name=db.Name(o.Item),o.Shop,Vendor=vendor?.Name??o.Store,Territory=vendor?.Territory??0,
                        Map=vendor?.Map??0,Npc=vendor?.Npc??0,X=vendor?.X??0,Y=vendor?.Y??0,Currency=cur,o.Prices[0].Cost,
                        o.Yield,Held=stock.Ready?stock.Held(o.Item):-1,Owned=Ownership(o.Item),Balance=Funds(cur),Cap=Cap(cur)});
                }
                return Json(new {Status="Completed",Message="",Total=total,Rows=rows});
            }
            if(framework!=null)stock=Capture();
            if(!stock.Ready)return Failure("Inventory unavailable.",q.Id);
            if(q.Op=="balance")return Funds(q.Currency) is int balance?
                Json(new {Status="Completed",Message="",q.Currency,Balance=balance,Cap=Cap(q.Currency)}):Failure("Unknown currency.",q.Id);
            if(!mutating)return Failure("Unknown operation.");
            if(inFlight!=null||auto)return Failure("Another transaction is active.",q.Id);
            Offer? offer=null;
            if(q.Op=="buy")
            {
                var options=db.ByItem.GetValueOrDefault(q.Item)?.Where(o=>o.Simple&&o.Shop==q.Shop&&o.Prices[0].Item==q.Currency).Take(2).ToArray();
                if(options?.Length!=1)return Failure("An unambiguous shop and payment are required.",q.Id,"VendorUnavailable");
                offer=options[0];
            }
            var r=new Receipt{Id=key,At=Clock(),Item=q.Item,Currency=q.Currency,Shop=q.Shop,Offer=offer?.Key??"",
                Limit=q.Limit,Reserve=q.Reserve,Requested=q.Quantity,MinRating=q.MinRating,TurnIn=q.Op=="turnin",Workshop=true};
            Begin(j,r);
            if(r.Pending)commands?.ProcessCommand("/sexchange review");
            return Json(r);
        }
        catch { return Failure("Unable to read request safely."); }
    }
    private int? Funds(uint id)=>stock.Ready&&stock.Wallet.TryGetValue(id,out var amount)?amount:null;
    private int? Cap(uint id)=>stock.Ready&&stock.Caps.TryGetValue(id,out var limit)?limit:null;
    private bool? Ownership(uint id)=>owned.TryGetValue(id,out bool yes)?yes:null;
    private static string StatusOf(string why)=>why is "InsufficientCurrency" or "CurrencyCapped" or "InventoryFull" or "VendorUnavailable"?why:"Failed";
    private bool Commit()
    {
        Changed();Flush();
        return !saveFailed;
    }
    private void Begin(Journal j,Receipt r)
    {
        if(inFlight!=null||j.History.ContainsKey(r.Id)) {r.Halt("A transaction is already pending.");return;}
        if(j.History.Values.Any(x=>x.Review && x.Item==r.Item))
        {r.Halt("Review the previous interrupted transaction in History.");return;}
        var error=Policy.Check(r,db,stock,j,Ownership(r.Item));
        if(error!=null)r.Halt(error,StatusOf(error));
        j.History[r.Id]=r;
        if(!Commit())r.Halt("Could not persist this request.");
        if(r.Pending){inFlight=r;deadline=Environment.TickCount64+300000;pendingInfo="";}
        else {Tell(r.Message);EndBatch();}
    }
    private void EndBatch(){auto=false;batch.Clear();autoShop=0;}
    private void StopPending(string why)
    {
        EndBatch();
        if(inFlight is {} r)
        {
            r.Halt(why,"Cancelled");
            inFlight=null;Commit();
        }
        lease.Release();
    }
    private void FinishReceipt(Receipt r)
    {
        inFlight=null;
        lease.Release();
        Tell(r.Message);
        if(!Commit()||r.Status!="Completed"||batch.Count==0)EndBatch();
        nextAutomatic=Environment.TickCount64+1500;
        nextRead=0;
    }
    private void Submit(Receipt r,bool native)
    {
        if(Book is not {} j||!CanStart||r.Status!="Accepted"||r!=inFlight)return;
        bool hasLease=false;
        try
        {
            stock=Capture();
            bool? unlock=ReadOwnership(r.Item);
            var error=Policy.Check(r,db,stock,j,unlock);
            if(error!=null){r.Halt(error,StatusOf(error));FinishReceipt(r);return;}
            if(native&&(!r.TurnIn&&db.Goods[r.Item].Action>0 && unlock==null||!Vendor(r,false)))
            {
                pendingInfo=r.TurnIn?"Select this item with only eligible copies in bags, or verify manually.":
                    "Open the exact shop and tab, or use manual verification.";
                if(auto){r.Halt(pendingInfo,"VendorUnavailable");FinishReceipt(r);}
                return;
            }
            if(!native&&r.TurnIn&&gui?.GetAddonByName("CollectablesShop").IsVisible!=true)
            {pendingInfo="Open the Collectable Appraiser first.";return;}
            if(!native&&!r.TurnIn&&!(gui?.GetAddonByName("Shop").IsVisible==true ||
                gui?.GetAddonByName("InclusionShop").IsVisible==true ||gui?.GetAddonByName("ShopExchangeItem").IsVisible==true||
                gui?.GetAddonByName("ShopExchangeCurrency").IsVisible==true||gui?.GetAddonByName("GrandCompanyExchange").IsVisible==true))
            {pendingInfo="Open the matching vendor first.";return;}
            if(!lease.TryAcquire())
            {
                pendingInfo="Busy · "+SentinelActivityLease.CurrentOwner;
                if(auto){r.Halt(pendingInfo);FinishReceipt(r);}
                return;
            }
            hasLease=true;
            r.Territory=client!.TerritoryType;
            r.Status=r.TurnIn?"TurningIn":"Purchasing";
            r.Issued=native;
            r.Message=native?"One request sent. Review any game prompt.":"Perform the exact transaction once in the game.";
            deadline=Environment.TickCount64+45000;
            pendingInfo="";
            // Persist before the only native side effect. Never reissue a sent action, even on timeout.
            if(!Commit()) {r.Halt("Save failed before dispatch.");r.Review=false;FinishReceipt(r);return;}
            if(native&&!Vendor(r,true)){r.Halt("Shop changed before dispatch.","VendorUnavailable");r.Review=false;FinishReceipt(r);}
            tickAt=0;
        }
        catch {r.Halt("Vendor state unreadable. Verify inventory before continuing.");FinishReceipt(r);}
        finally {if(hasLease && r!=inFlight)lease.Release();}
    }

    private bool RequestLine(Journal j,Entry line)
    {
        if(!CanStart || inFlight!=null||auto&&j.ReviewEach||!line.Enabled || !db.ByKey.TryGetValue(line.Offer,out var o) || !o.Simple)return false;
        stock=Capture();
        if(!stock.Ready||Funds(o.Prices[0].Item) is not int funds)return false;
        var ownedNow=ReadOwnership(o.Item);
        var amount=line.Next(o,stock.Held(o.Item),funds,stock.Room(db.Goods[o.Item],j.FreeSlots),ownedNow);
        if(amount<1)return false;
        var r=new Receipt{Id=Guid.NewGuid(),Line=line.Id,At=Clock(),Item=o.Item,Shop=o.Shop,Currency=o.Prices[0].Item,
            Requested=amount,Limit=(int)(line.Limit-line.Spent),Reserve=line.Reserve,Offer=line.Offer};
        Begin(j,r);
        if(r.Pending && auto)Submit(r,true);
        return r.Pending;
    }

    private void Tick(Journal j)
    {
        long ms=Environment.TickCount64;
        if(inFlight is not {} r)
        {
            if(auto && ms>=nextAutomatic)
            {
                if(!batch.TryDequeue(out var id)||j.Current.Lines.SingleOrDefault(x=>x.Id==id) is not {} line||
                   !db.ByKey.TryGetValue(line.Offer,out var o)||o.Shop!=autoShop||!RequestLine(j,line))
                {EndBatch();Tell("List stopped. Check stock, approvals, reserve and vendor.");}
            }
            return;
        }
        if(ms>deadline||r.Status!="Accepted"&&(!CanStart||client?.TerritoryType!=r.Territory||!lease.IsHeld))
        {
            r.Halt("Timed out or interrupted. Verify the game balance before continuing.");
            FinishReceipt(r);
            return;
        }
        if(r.Status=="Accepted")return;
        stock=Capture();
        if(!stock.Ready||Funds(r.Currency) is not int balance)return;
        var observedLine=r.Line==Guid.Empty?null:j.Lists.SelectMany(x=>x.Lines).FirstOrDefault(x=>x.Id==r.Line);
        if(r.Observe(stock.Held(r.Item),balance,observedLine))FinishReceipt(r);
    }
}
