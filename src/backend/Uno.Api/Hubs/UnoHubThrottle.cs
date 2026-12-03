using Microsoft.AspNetCore.SignalR;
using System.Threading.RateLimiting;

namespace Uno.Api.Hubs;

public sealed class UnoHubThrottle(Rooms.RoomStore rooms) : IHubFilter
{
    private static readonly object LimiterKey = new();
    public enum Admission { Allowed, Throttled, Capacity }
    public sealed class SharedBuckets(int capacity = 10000)
    {
        private readonly object gate = new();
        private readonly Dictionary<string,(double Tokens,long Updated,LinkedListNode<string> Node)> entries = new();
        private readonly LinkedList<string> recency = new();
        public int Count { get { lock(gate) return entries.Count; } }
        public Admission Acquire(string key,long now)
        {
            lock(gate)
            {
                // Oldest entries first: at most 64 removals per invocation.
                for(var i=0;i<64 && recency.First is {} oldest;i++)
                {
                    if(now-entries[oldest.Value].Updated<=60000) break;
                    entries.Remove(oldest.Value);
                    recency.RemoveFirst();
                }
                if(!entries.TryGetValue(key,out var previous))
                {
                    if(entries.Count>=capacity) return Admission.Capacity;
                    previous=(40d,now,recency.AddLast(key));
                }
                else
                {
                    recency.Remove(previous.Node);
                    recency.AddLast(previous.Node);
                }
                var tokens=Math.Min(40,previous.Tokens+Math.Max(0,now-previous.Updated)*0.02);
                entries[key]=(Math.Max(0,tokens-1),now,previous.Node);
                return tokens>=1 ? Admission.Allowed : Admission.Throttled;
            }
        }
    }
    private static readonly SharedBuckets IpBuckets = new();
    private static readonly SharedBuckets SeatBuckets = new();
    public static bool AllowsInvocation(Admission ip, Admission? seat) =>
        ip != Admission.Throttled &&
        (seat is null ? ip == Admission.Allowed : seat == Admission.Allowed);

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var admission = context.ServiceProvider.GetService<Rooms.RuntimeAdmission>();
        using var ticket = admission?.TryEnter();
        if (admission is not null && ticket is null) { context.Context.Abort(); throw new HubException("Server deployment in progress. Reconnect shortly."); }
        var ip = context.Context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var now = Environment.TickCount64;
        var ipAdmission = IpBuckets.Acquire(ip,now);
        if (ipAdmission == Admission.Throttled) throw new HubException("Too many requests. Try again shortly.");
        Admission? seatAdmission = null;
        if (context.HubMethodArguments.Count>=2 && context.HubMethodArguments[0] is string code && context.HubMethodArguments[1] is string token && token.Length==64 &&
            rooms.IsKnownCredential(code, token))
            seatAdmission = SeatBuckets.Acquire(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))),now);
        if (!AllowsInvocation(ipAdmission,seatAdmission))
            throw new HubException("Too many requests. Try again shortly.");
        if (!context.Context.Items.TryGetValue(LimiterKey, out var value))
        {
            value = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
            {
                TokenLimit = 20, TokensPerPeriod = 10, ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                AutoReplenishment = false, QueueLimit = 0
            });
            context.Context.Items[LimiterKey] = value;
        }
        var limiter = (TokenBucketRateLimiter)value!;
        limiter.TryReplenish();
        using var lease = limiter.AttemptAcquire();
        if (!lease.IsAcquired) throw new HubException("Too many requests. Try again shortly.");
        return await next(context);
    }
    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        var admission = context.ServiceProvider.GetService<Rooms.RuntimeAdmission>();
        if (admission is not null && !admission.RegisterConnection(context.Context.ConnectionId, context.Context.Abort))
        { context.Context.Abort(); return; }
        try { await next(context); }
        catch { admission?.UnregisterConnection(context.Context.ConnectionId); throw; }
    }
    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        var admission = context.ServiceProvider.GetService<Rooms.RuntimeAdmission>();
        using var ticket = admission?.TryEnter();
        admission?.UnregisterConnection(context.Context.ConnectionId);
        try { if (admission is null || ticket is not null) await next(context, exception); }
        finally
        {
            if (context.Context.Items.Remove(LimiterKey, out var value) && value is IDisposable disposable)
                disposable.Dispose();
        }
    }
}
