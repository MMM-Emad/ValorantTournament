using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services
{
    // GET /health is anonymous and exempt from rate limiting on purpose (a
    // monitor must never throttle itself into looking like an outage), so the
    // endpoint itself must be cheap to hammer: without this cache every hit
    // opened a database connection, and a trivial request loop could drain
    // the connection pool — worst exactly when the database is slow and each
    // check holds its connection for the full timeout.
    //
    // So the result is cached: 10s when healthy, 5s when degraded (recovery
    // shows up sooner, but a loop still cannot beat on a down database).
    // A monitor polling every minute notices at most a 10s detection delay.
    // Concurrent requests on a stale cache share ONE evaluation
    // (single-flight) instead of stampeding the database together.
    //
    // Singleton: the cache has to outlive a single request. AppDbContext is
    // scoped, so each real evaluation opens its own scope.
    public sealed class CachedDatabaseHealthCheck
    {
        public static readonly TimeSpan HealthyTtl = TimeSpan.FromSeconds(10);
        public static readonly TimeSpan DegradedTtl = TimeSpan.FromSeconds(5);

        private readonly Func<CancellationToken, Task<HealthCheckResult>> _evaluate;
        private readonly TimeProvider _clock;
        private readonly TimeSpan _healthyTtl;
        private readonly TimeSpan _degradedTtl;

        private readonly object _gate = new();
        private HealthCheckResult? _cached;
        private DateTimeOffset _expiresAt;
        private Task<HealthCheckResult>? _inFlight;

        public CachedDatabaseHealthCheck(IServiceScopeFactory scopeFactory)
            : this(
                async cancellationToken =>
                {
                    var scope = scopeFactory.CreateScope();
                    var abandoned = false;
                    try
                    {
                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        return await DatabaseHealthCheck.EvaluateAsync(
                            token => db.Database.CanConnectAsync(token),
                            cancellationToken: cancellationToken,
                            // A check that outlives the timeout still holds
                            // this scope's DbContext; dispose only when it
                            // truly finishes.
                            onAbandoned: check =>
                            {
                                abandoned = true;
                                _ = check.ContinueWith(
                                    _ => scope.Dispose(), TaskScheduler.Default);
                            });
                    }
                    finally
                    {
                        if (!abandoned)
                            scope.Dispose();
                    }
                },
                TimeProvider.System,
                HealthyTtl,
                DegradedTtl)
        {
        }

        // Seam for tests: a counting/blocking evaluator and a fake clock, so
        // TTL and single-flight behaviour need no real sleeps. Registered in
        // DI through a factory that picks the scope-factory constructor.
        public CachedDatabaseHealthCheck(
            Func<CancellationToken, Task<HealthCheckResult>> evaluate,
            TimeProvider clock,
            TimeSpan healthyTtl,
            TimeSpan degradedTtl)
        {
            _evaluate = evaluate;
            _clock = clock;
            _healthyTtl = healthyTtl;
            _degradedTtl = degradedTtl;
        }

        public async Task<HealthCheckResult> GetAsync(CancellationToken cancellationToken = default)
        {
            Task<HealthCheckResult> evaluation;

            lock (_gate)
            {
                if (_cached is not null && _clock.GetUtcNow() < _expiresAt)
                    return Fresh(_cached);

                // A completed in-flight task means its result is already in
                // the cache above (and just found expired), so start a new
                // evaluation rather than reusing the stale task. This also
                // covers an evaluation that finished synchronously, before
                // the assignment below could store it.
                if (_inFlight is null || _inFlight.IsCompleted)
                    _inFlight = EvaluateAndCacheAsync();

                evaluation = _inFlight;
            }

            // WaitAsync, not the evaluation's own token: one caller hanging
            // up must not cancel the shared check for everyone else, and a
            // cancelled caller must not leave a bogus degraded result cached.
            // The evaluation itself runs uncancelled — DatabaseHealthCheck's
            // 3s timeout is what bounds it.
            var result = await evaluation.WaitAsync(cancellationToken);
            return Fresh(result);
        }

        private async Task<HealthCheckResult> EvaluateAndCacheAsync()
        {
            HealthCheckResult result;
            try
            {
                result = await _evaluate(CancellationToken.None);
            }
            catch (Exception)
            {
                // EvaluateAsync already maps database failures to degraded;
                // this catches the plumbing around it (scope creation, DI)
                // so a faulted task can never wedge the cache.
                result = new HealthCheckResult(false, "degraded", "unreachable", DateTime.UtcNow);
            }

            lock (_gate)
            {
                _cached = result;
                _expiresAt = _clock.GetUtcNow() + (result.IsHealthy ? _healthyTtl : _degradedTtl);
                _inFlight = null;
            }

            return result;
        }

        // The verdict may be up to a TTL old; the timestamp should not
        // pretend otherwise, so utc is always the moment of this response.
        private HealthCheckResult Fresh(HealthCheckResult result) =>
            result with { Utc = _clock.GetUtcNow().UtcDateTime };
    }
}
