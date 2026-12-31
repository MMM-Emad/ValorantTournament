using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

namespace ValorantTournament.API.Hubs
{
    // UseRateLimiter only sees HTTP. Once the WebSocket is open, a signed-in
    // client could invoke JoinMatch thousands of times a second, each frame
    // running the stamp + access queries straight against SQL. Hub methods
    // here are only join/leave (messages go through REST with its own
    // per-player limit), and a real client joins a handful of rooms per
    // page.
    //
    // The window is keyed by user, not connection: keyed by connection
    // it wiped on disconnect, so reconnecting (240 negotiates a minute
    // under the global limiter, 20 joins each) multiplied the budget
    // into thousands of join queries a minute from one account. 60
    // invocations a minute per user across all their connections is
    // generous headroom -- several tabs joining and rejoining rooms,
    // reconnect storms included -- that still caps the frame flood,
    // and the window survives disconnects. Concurrent connections per
    // user are capped too: past ten tabs' worth, a connection is
    // farming sweep work and group fan-out, so the excess is aborted
    // at connect time.
    public sealed class HubInvocationRateLimitFilter : IHubFilter
    {
        private const int MaxInvocationsPerMinutePerUser = 60;
        private const int MaxConnectionsPerUser = 10;
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        // Per-user invocation windows. Entries are pruned lazily (see
        // PruneExpiredWindows) rather than on disconnect: the window
        // outliving the connection is the point.
        private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _calls = new();

        // Live connections, for the per-user cap. The count dictionary
        // is only touched under _connectionGate, and a connection is
        // counted exactly once: registered at connect, removed at
        // disconnect, with the removal gating the decrement so a
        // disconnect for a refused (never registered) connection
        // cannot decrement someone else's count.
        private readonly ConcurrentDictionary<string, string> _connectionUsers = new();
        private readonly Dictionary<string, int> _connectionCounts = new();
        private readonly object _connectionGate = new();

        private long _lastPruneTick;

        public async ValueTask<object?> InvokeMethodAsync(
            HubInvocationContext invocationContext,
            Func<HubInvocationContext, ValueTask<object?>> next)
        {
            var userKey = UserKey(invocationContext.Context);
            var now = DateTimeOffset.UtcNow;
            while (true)
            {
                var calls = _calls.GetOrAdd(userKey, _ => new Queue<DateTimeOffset>());
                lock (calls)
                {
                    // A prune may have removed this queue after GetOrAdd
                    // returned it; counting on the orphan would lose
                    // the invocation. Retry on the live entry.
                    if (!_calls.TryGetValue(userKey, out var live) || live != calls)
                        continue;
                    while (calls.Count > 0 && now - calls.Peek() >= Window)
                        calls.Dequeue();
                    if (calls.Count >= MaxInvocationsPerMinutePerUser)
                        throw new HubException("Too many requests. Slow down and try again.");
                    calls.Enqueue(now);
                }
                break;
            }
            PruneExpiredWindows(now);
            return await next(invocationContext);
        }

        public Task OnConnectedAsync(
            HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
        {
            var userKey = UserKey(context.Context);
            bool excess;
            lock (_connectionGate)
            {
                var count = _connectionCounts.GetValueOrDefault(userKey);
                excess = count >= MaxConnectionsPerUser;
                if (!excess)
                {
                    _connectionCounts[userKey] = count + 1;
                    _connectionUsers[context.Context.ConnectionId] = userKey;
                }
            }

            if (excess)
            {
                // Refused connections are not registered, so the
                // disconnect that follows the abort finds nothing to
                // decrement. next is not called: the hub's own
                // OnConnectedAsync (none today) must not run for a
                // connection that is being dropped.
                context.Context.Abort();
                return Task.CompletedTask;
            }

            return next(context);
        }

        public Task OnDisconnectedAsync(
            HubLifetimeContext context, Exception? exception,
            Func<HubLifetimeContext, Exception?, Task> next)
        {
            lock (_connectionGate)
            {
                if (_connectionUsers.TryRemove(context.Context.ConnectionId, out var userKey)
                    && _connectionCounts.TryGetValue(userKey, out var count))
                {
                    if (count <= 1)
                        _connectionCounts.Remove(userKey);
                    else
                        _connectionCounts[userKey] = count - 1;
                }
            }
            return next(context, exception);
        }

        // Windows for users who invoked once and never came back would
        // otherwise accumulate for the life of the process. Past a
        // size where that matters, drop the fully expired ones, at
        // most twice a minute so the sweep itself stays cheap.
        private void PruneExpiredWindows(DateTimeOffset now)
        {
            if (_calls.Count <= 4096)
                return;
            var tick = Environment.TickCount64;
            var last = Interlocked.Read(ref _lastPruneTick);
            if (tick - last < 30_000
                || Interlocked.CompareExchange(ref _lastPruneTick, tick, last) != last)
                return;

            foreach (var (userKey, calls) in _calls)
            {
                lock (calls)
                {
                    while (calls.Count > 0 && now - calls.Peek() >= Window)
                        calls.Dequeue();
                    if (calls.Count == 0)
                        // Only our own entry: a fresh invocation may
                        // have registered a newer queue under the key.
                        ((ICollection<KeyValuePair<string, Queue<DateTimeOffset>>>)_calls)
                            .Remove(new KeyValuePair<string, Queue<DateTimeOffset>>(userKey, calls));
                }
            }
        }

        // The hub is [Authorize], so a user id is always there; the
        // connection fallback only keeps a hypothetical anonymous
        // connection on its own window instead of one shared bucket.
        private static string UserKey(HubCallerContext context)
        {
            var userId = context.User?.FindFirstValue("uid")
                ?? context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? context.User?.FindFirstValue("sub")
                ?? context.User?.FindFirstValue("nameid");
            return string.IsNullOrEmpty(userId)
                ? "conn:" + context.ConnectionId
                : "user:" + userId;
        }
    }
}
