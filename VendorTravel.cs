using SentinelCore;
using SentinelCore.Navigation;

namespace SentinelExchange;

// One confirmation covers exactly one physical counter from a particular
// world and territory. Other shops can use the same destination aetheryte.
internal sealed record FareApproval(Seller Seller,uint Origin,uint World,int Cost,long Until)
{
    internal bool Matches(Seller seller,uint origin,uint world,int? cost,long now) =>
        Seller==seller && Origin==origin && World==world && Cost==cost && Cost>=0 && now<=Until;
}

internal sealed class VendorTravel : IDisposable
{
    private readonly MtrLease route=new("SentinelExchange",0);
    private readonly SentinelActivityLease activity=new("SentinelExchange");
    private long deadline;
    private uint destination;
    internal bool Active=>destination!=0;

    // Hub recognizes a supervised external handoff separately from an MTR
    // walking path. Report no merchant, price, destination or route data.
    internal MtrStatus? Status(uint territory) =>
        Active && territory!=0 && activity.IsHeld && route.Held ? new MtrStatus
        {
            Plugin="SentinelExchange", Workflow="Vendor teleport", Territory=territory,
            Owns=true, Busy=true, Mode="External", Motion="Teleporting",
            Status="Waiting for Lifestream arrival"
        } : null;

    // Keep these leases separate from the merchant callback lease. On a
    // conflict never enqueue a later teleport or stop somebody else's path.
    internal bool TryStart(uint target,long now,Func<bool> dispatch)
    {
        if(Active || target==0)return false;
        bool accepted=false;
        try
        {
            if(!activity.TryAcquire() || !route.Acquire())return false;
            destination=target;
            deadline=now+45000;
            accepted=dispatch();
            return accepted;
        }
        finally { if(!accepted)Reset(); }
    }

    internal bool Update(long now,uint territory,bool ready)
    {
        if(!Active)return false;
        bool timeout=now>=deadline;
        if(timeout || ready && territory==destination)Reset();
        return timeout;
    }

    internal void Reset()
    {
        route.Release();
        activity.Release();
        destination=0;
    }

    public void Dispose()
    {
        Reset();
        route.Dispose();
        activity.Dispose();
    }
}
