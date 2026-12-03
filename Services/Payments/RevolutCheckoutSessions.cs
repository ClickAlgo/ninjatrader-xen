using Microsoft.Extensions.Caching.Memory;

namespace NinjaTrader_Xen.Services.Payments;

// Single-instance cache: see REVOLUT_PAYMENTS.md for affinity and restart limitations.
public sealed class RevolutCheckoutSessions(IMemoryCache cache, TimeProvider clock)
{
    public sealed class Session(int subscriberId, bool sandbox, RevolutQuote quote, DateTimeOffset expiresAt)
    {
        public Guid Reference { get; } = Guid.NewGuid();
        public int SubscriberId { get; } = subscriberId;
        public bool Sandbox { get; } = sandbox;
        public RevolutQuote Quote { get; } = quote;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal RevolutOrder? Order { get; set; }
        internal bool Attempted { get; set; }
    }
    public Guid Add(int subscriber, bool sandbox, RevolutQuote quote)
    {
        var session = new Session(subscriber, sandbox, quote, clock.GetUtcNow().AddMinutes(20));
        cache.Set("nx-revolut:" + session.Reference, session, TimeSpan.FromMinutes(20));
        return session.Reference;
    }
    public Session? Find(Guid id, int subscriber, bool sandbox, RevolutQuote quote) =>
        cache.TryGetValue<Session>("nx-revolut:" + id, out var session) && session is not null
        && session.ExpiresAt > clock.GetUtcNow() && session.SubscriberId == subscriber
        && session.Sandbox == sandbox && session.Quote == quote ? session : null;

    public async Task<RevolutOrder> GetOrCreateAsync(Session session, RevolutMerchantClient merchant, CancellationToken ct)
    {
        await session.Gate.WaitAsync(ct);
        try
        {
            if (session.ExpiresAt <= clock.GetUtcNow() || session.Sandbox != merchant.IsSandbox)
                throw new InvalidOperationException("Expired payment context.");
            if (session.Order is not null) return session.Order;
            if (session.Attempted)
                return session.Order = await merchant.GetByReferenceAsync(session.Reference, ct)
                    ?? throw new InvalidOperationException("Previous order could not be recovered; do not create another order automatically.");
            session.Attempted = true; // Set before the network call: timeouts may still have created an order.
            return session.Order = await merchant.CreateAsync(session.Reference, session.SubscriberId, session.Quote, ct);
        }
        finally { session.Gate.Release(); }
    }
}
