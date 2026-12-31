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

        // Hard cap on tracked IPs, enforced by evicting the
        // least-recently-active entry instead of refusing new keys: the
        // old refusal meant a bot that filled the cap with fresh IPs
        // 429'd every legitimate sender until those entries aged out of
        // the day window, up to 24 hours later. Eviction only resets
        // the evicted IP's window, and reaching it takes 10,000 distinct
        // IPs more recently active than that one.
        private const int MaxTrackedKeys = 10_000;
        private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);
        private DateTime _lastSweep = DateTime.MinValue;

        private static readonly TimeSpan HourWindow = TimeSpan.FromHours(1);
        private static readonly TimeSpan DayWindow = TimeSpan.FromDays(1);

        private sealed class Entry
        {
            public required string Key;
            public readonly List<DateTime> Hits = new();
        }

        // Dictionary for lookup, linked list in last-activity order for
        // O(1) eviction of the oldest entry; both only touched under
        // _gate, and TryConsume is atomic under it, so an entry is
        // never evicted while a call is using it.
        private readonly Dictionary<string, LinkedListNode<Entry>> _hits = new();
        private readonly LinkedList<Entry> _byRecency = new();
        private readonly object _gate = new();

        // Returns null when the call may go through, or the message to send back.
        public string? TryConsume(string key)
        {
            var now = DateTime.UtcNow;

            lock (_gate)
            {
                // A sweep is O(n) inside the lock, so it runs at most
                // once a minute no matter how many distinct IPs arrive.
                if (_hits.Count > SweepThreshold && now - _lastSweep >= SweepInterval)
                {
                    _lastSweep = now;
                    Sweep(now);
                }

                if (!_hits.TryGetValue(key, out var node))
                {
                    while (_hits.Count >= MaxTrackedKeys)
                        EvictOldest();

                    node = _byRecency.AddLast(new Entry { Key = key });
                    _hits[key] = node;
                }
                else
                {
                    // Any attempt, refused or not, is activity: an IP
                    // still hitting its limit must not be the one evicted
                    // (and thereby handed a fresh window) under pressure.
                    _byRecency.Remove(node);
                    _byRecency.AddLast(node);
                }

                var hits = node.Value.Hits;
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
            var node = _byRecency.First;
            while (node is not null)
            {
                var next = node.Next;
                node.Value.Hits.RemoveAll(hit => now - hit > DayWindow);
                if (node.Value.Hits.Count == 0)
                {
                    _byRecency.Remove(node);
                    _hits.Remove(node.Value.Key);
                }
                node = next;
            }
        }

        // Runs inside the lock, only when a new key arrives at the cap.
        private void EvictOldest()
        {
            var oldest = _byRecency.First!;
            _byRecency.RemoveFirst();
            _hits.Remove(oldest.Value.Key);
        }
    }
}
