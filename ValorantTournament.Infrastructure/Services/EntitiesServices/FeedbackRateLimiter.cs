namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // Sliding window per IP for the public contact form: 3 an hour, 10 a day. In memory
    // on purpose - the API runs as a single instance and this must not cost a package
    // or a table. Registered as a singleton, so the window survives across requests.
    public class FeedbackRateLimiter
    {
        private const int PerHour = 3;
        private const int PerDay = 10;
        private const int SweepThreshold = 512;

        // A sweep is O(n) inside the lock, so it runs at most once a
        // minute no matter how many distinct IPs arrive; the hard cap
        // bounds memory when a flood of fresh IPs outruns the sweep.
        private const int MaxTrackedKeys = 10_000;
        private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);
        private DateTime _lastSweep = DateTime.MinValue;

        private static readonly TimeSpan HourWindow = TimeSpan.FromHours(1);
        private static readonly TimeSpan DayWindow = TimeSpan.FromDays(1);

        private readonly Dictionary<string, List<DateTime>> _hits = new();
        private readonly object _gate = new();

        // Returns null when the call may go through, or the message to send back.
        public string? TryConsume(string key)
        {
            var now = DateTime.UtcNow;

            lock (_gate)
            {
                if (_hits.Count > SweepThreshold && now - _lastSweep >= SweepInterval)
                {
                    _lastSweep = now;
                    Sweep(now);
                }

                if (!_hits.TryGetValue(key, out var hits))
                {
                    if (_hits.Count >= MaxTrackedKeys)
                        return "Too many messages right now. Try again later.";

                    hits = new List<DateTime>();
                    _hits[key] = hits;
                }

                hits.RemoveAll(hit => now - hit > DayWindow);

                int lastHour = hits.Count(hit => now - hit <= HourWindow);

                if (lastHour >= PerHour)
                    return $"Too many messages from here: {PerHour} an hour is the limit. Try again later.";

                if (hits.Count >= PerDay)
                    return $"Too many messages from here: {PerDay} a day is the limit. Try again tomorrow.";

                hits.Add(now);
                return null;
            }
        }

        // Drops keys with nothing left in the day window, so a busy day cannot grow the
        // dictionary forever. Runs inside the lock.
        private void Sweep(DateTime now)
        {
            var stale = new List<string>();

            foreach (var pair in _hits)
            {
                pair.Value.RemoveAll(hit => now - hit > DayWindow);

                if (pair.Value.Count == 0)
                    stale.Add(pair.Key);
            }

            foreach (var key in stale)
                _hits.Remove(key);
        }
    }
}
