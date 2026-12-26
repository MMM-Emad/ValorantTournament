namespace ValorantTournament.Infrastructure.Services
{
    // What GET /health answers. Deliberately coarse: an uptime monitor (and
    // anyone else who finds the endpoint) learns "up" or "degraded" and
    // nothing about why — no exception text, no server or database names.
    public sealed record HealthCheckResult(bool IsHealthy, string Status, string Database, DateTime Utc)
    {
        public int HttpStatusCode => IsHealthy ? 200 : 503;
    }

    // The health decision on its own, away from the controller, so the mapping
    // (reachable -> 200 ok, anything else -> 503 degraded) can be unit tested
    // without a web host. Lives in Infrastructure because that is what the
    // local test project references.
    public static class DatabaseHealthCheck
    {
        // A monitor polling every minute should get a fast, definite answer.
        // If the database cannot say yes inside this window, the answer is no;
        // waiting on a hung connection only delays the alert.
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

        public static async Task<HealthCheckResult> EvaluateAsync(
            Func<CancellationToken, Task<bool>> canConnect,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default,
            Action<Task>? onAbandoned = null)
        {
            var limit = timeout ?? DefaultTimeout;
            var reachable = false;
            var timeoutSource =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            try
            {
                timeoutSource.CancelAfter(limit);

                var check = canConnect(timeoutSource.Token);

                // Race the check against the clock as well as cancelling it:
                // a provider that ignores the token must not hold /health open.
                var finished = await Task.WhenAny(check, Task.Delay(limit));

                if (finished == check)
                {
                    reachable = await check;
                    timeoutSource.Dispose();
                }
                else
                {
                    // The check is still running against the caller's
                    // DbContext: disposing the token source (or the scope
                    // behind it) now would pull the rug from under it.
                    // Both wait for the abandoned task to actually finish.
                    _ = check.ContinueWith(
                        task =>
                        {
                            _ = task.Exception;
                            timeoutSource.Dispose();
                        },
                        TaskScheduler.Default);
                    onAbandoned?.Invoke(check);
                }
            }
            catch (Exception)
            {
                timeoutSource.Dispose();
                // Unreachable, timed out, bad connection string — from the
                // monitor's side these are all the same answer. The detail
                // belongs in the server logs, not in a public response.
                reachable = false;
            }

            return reachable
                ? new HealthCheckResult(true, "ok", "ok", DateTime.UtcNow)
                : new HealthCheckResult(false, "degraded", "unreachable", DateTime.UtcNow);
        }
    }
}
