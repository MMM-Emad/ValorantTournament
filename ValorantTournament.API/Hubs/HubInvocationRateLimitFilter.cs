using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace ValorantTournament.API.Hubs
{
    // UseRateLimiter only sees HTTP. Once the WebSocket is open, a signed-in
    // client could invoke JoinMatch thousands of times a second, each frame
    // running the stamp + access queries straight against SQL. Hub methods
    // here are only join/leave (messages go through REST with its own
    // per-player limit), and a real client joins a handful of rooms per
    // page, so 20 invocations a minute per connection is generous headroom
    // that still caps the frame flood. Entries die with the connection.
    public sealed class HubInvocationRateLimitFilter : IHubFilter
    {
        private const int MaxInvocationsPerMinute = 20;
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _calls = new();

        public async ValueTask<object?> InvokeMethodAsync(
            HubInvocationContext invocationContext,
            Func<HubInvocationContext, ValueTask<object?>> next)
        {
            var connectionId = invocationContext.Context.ConnectionId;
            var now = DateTimeOffset.UtcNow;
            var calls = _calls.GetOrAdd(connectionId, _ => new Queue<DateTimeOffset>());
            lock (calls)
            {
                while (calls.Count > 0 && now - calls.Peek() >= Window)
                    calls.Dequeue();
                if (calls.Count >= MaxInvocationsPerMinute)
                    throw new HubException("Too many requests. Slow down and try again.");
                calls.Enqueue(now);
            }
            return await next(invocationContext);
        }

        public Task OnConnectedAsync(
            HubLifetimeContext context, Func<HubLifetimeContext, Task> next) =>
            next(context);

        public Task OnDisconnectedAsync(
            HubLifetimeContext context, Exception? exception,
            Func<HubLifetimeContext, Exception?, Task> next)
        {
            _calls.TryRemove(context.Context.ConnectionId, out _);
            return next(context, exception);
        }
    }
}
