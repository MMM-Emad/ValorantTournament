using System.Collections.Concurrent;

namespace ValorantTournament.Infrastructure.Services.AuthenticationServices
{
    // The hub has always checked the sst claim; REST did not, so an access
    // token minted before a password change kept working until it expired
    // even though the player was told other sessions had been signed out.
    // OnTokenValidated now runs the same check, and this cache keeps it
    // from becoming a database query on every request: the account's
    // current stamp is remembered for a minute, so the hot path is a
    // dictionary hit.
    //
    // Staleness is bounded two ways. The TTL caps it at a minute even if
    // nothing invalidates, and the operations that rotate the stamp
    // (password change, password reset, email change) invalidate their
    // entry after committing, which makes the kill near-instant on this
    // instance. The site runs as a single instance (see OPS.md), so a
    // process-local cache is the whole story; a second instance would
    // still be bounded by the TTL.
    public sealed class SecurityStampCache
    {
        public static SecurityStampCache Shared { get; } = new();

        // Convenience for the stamp-rotating call sites, which have no
        // cache instance of their own.
        public static void InvalidateUser(string userId) => Shared.Invalidate(userId);

        private sealed record Entry(string? Stamp, DateTimeOffset ExpiresAt);

        private readonly ConcurrentDictionary<string, Entry> _entries = new();

        // Single-flight load gates, one per account with a load in
        // flight. Without them, the first page load after the TTL
        // expired fired its parallel requests (4-6 is normal) straight
        // at AspNetUsers for the same stamp. Gates are dropped once the
        // table grows past the threshold below; a waiter already holding
        // a dropped gate still finishes on it, and a newcomer creating a
        // second gate for the same account costs at most one duplicate
        // load — the generation check below keeps either store correct.
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _loadGates = new();
        private readonly TimeSpan _ttl;
        private readonly int _maxEntries;
        private readonly Func<DateTimeOffset> _clock;
        private readonly object _pruneLock = new();

        // Bumped on every invalidation. A load that started before an
        // invalidation may be carrying the pre-rotation stamp (its SELECT
        // executed before the commit but returned after it); storing that
        // value would resurrect the old stamp and reject the player's
        // fresh token for up to the TTL. Loads therefore only store when
        // the generation is unchanged since they started, and reload once
        // when it moved. Global rather than per-user: a discarded store
        // for an unrelated account costs one extra load, nothing more.
        private long _generation;

        public SecurityStampCache(
            TimeSpan? ttl = null,
            int maxEntries = 10_000,
            Func<DateTimeOffset>? clock = null)
        {
            _ttl = ttl ?? TimeSpan.FromSeconds(60);
            _maxEntries = Math.Max(1, maxEntries);
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        public int Count => _entries.Count;

        public void Invalidate(string userId)
        {
            Interlocked.Increment(ref _generation);
            _entries.TryRemove(userId, out _);
        }

        // True when the token may proceed. A token with no sst claim was
        // minted before the claim existed and skips the check until it
        // expires, exactly as in the hub. loadStamp returns the account's
        // current stamp (empty string for a null stamp, matching how the
        // claim is minted), or null when the account no longer exists —
        // a deleted account never matches. It runs only on a cache miss.
        public Task<bool> ValidateAsync(
            string userId,
            string? stampClaim,
            Func<Task<string?>> loadStamp) =>
            ValidateAsync(userId, stampClaim, _ => loadStamp(), CancellationToken.None);

        public async Task<bool> ValidateAsync(
            string userId,
            string? stampClaim,
            Func<CancellationToken, Task<string?>> loadStamp,
            CancellationToken cancellationToken)
        {
            if (stampClaim is null)
                return true;

            if (TryGetFresh(userId, out var cached))
                return Matches(stampClaim, cached);

            var gate = _loadGates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            // A caller that disconnects while queued stops waiting here;
            // the load it was queued behind is unaffected, and the next
            // caller through the gate re-checks the cache before loading.
            await gate.WaitAsync(cancellationToken);
            try
            {
                // The load we queued behind may have filled the cache.
                if (TryGetFresh(userId, out cached))
                    return Matches(stampClaim, cached);

                return await LoadAndValidateAsync(userId, stampClaim, loadStamp, cancellationToken);
            }
            finally
            {
                gate.Release();
                if (_loadGates.Count > 1024)
                    _loadGates.TryRemove(userId, out _);
            }
        }

        // Bulk validation for the hub sweep: at 1,000 connections the
        // per-user ValidateAsync loop turned a TTL expiry into up to
        // 1,000 sequential stamp queries in one tick. Fresh entries
        // answer from memory; every miss rides one loader call (the
        // caller runs a single WHERE Id IN (...) query). The loader
        // returns only accounts that exist, mapped to their stamp
        // (empty string for a null stamp); an absent id is a deleted
        // account. A null claim skips the stamp check but still
        // requires the account to exist, matching the sweep's old
        // legacy-token rule. Generation handling mirrors the single
        // load: an invalidation mid-load discards the store and
        // reloads once.
        public async Task<IReadOnlyDictionary<(string UserId, string? StampClaim), bool>>
            ValidateManyAsync(
                IReadOnlyCollection<(string UserId, string? StampClaim)> checks,
                Func<IReadOnlyCollection<string>, Task<IReadOnlyDictionary<string, string>>> loadStamps)
        {
            var results = new Dictionary<(string, string?), bool>();
            var misses = new HashSet<string>();
            foreach (var (userId, claim) in checks)
            {
                if (claim is not null && TryGetFresh(userId, out var cached))
                    results[(userId, claim)] = Matches(claim, cached);
                else
                    misses.Add(userId);
            }
            if (misses.Count == 0)
                return results;

            IReadOnlyDictionary<string, string> loaded;
            for (var attempt = 0; ; attempt++)
            {
                var generation = Volatile.Read(ref _generation);
                loaded = await loadStamps(misses);
                if (Volatile.Read(ref _generation) == generation)
                {
                    foreach (var userId in misses)
                        Store(userId, new Entry(
                            loaded.TryGetValue(userId, out var stamp) ? stamp : null,
                            _clock() + _ttl));
                    break;
                }
                if (attempt == 1)
                    break;
            }

            foreach (var (userId, claim) in checks)
            {
                if (results.ContainsKey((userId, claim)))
                    continue;
                var exists = loaded.TryGetValue(userId, out var current);
                results[(userId, claim)] = claim is null
                    ? exists
                    : exists && Matches(claim, current);
            }
            return results;
        }

        private bool TryGetFresh(string userId, out string? stamp)
        {
            if (_entries.TryGetValue(userId, out var cached) && cached.ExpiresAt > _clock())
            {
                stamp = cached.Stamp;
                return true;
            }
            stamp = null;
            return false;
        }

        private async Task<bool> LoadAndValidateAsync(
            string userId,
            string stampClaim,
            Func<CancellationToken, Task<string?>> loadStamp,
            CancellationToken cancellationToken)
        {
            for (var attempt = 0; ; attempt++)
            {
                var generation = Volatile.Read(ref _generation);
                var stamp = await loadStamp(cancellationToken);

                if (Volatile.Read(ref _generation) == generation)
                {
                    Store(userId, new Entry(stamp, _clock() + _ttl));
                    return Matches(stampClaim, stamp);
                }

                // An invalidation landed while loading: the value just
                // read may predate the rotation, so never store it. The
                // request that raced the change is judged on a fresh
                // read instead — the old token stays rejected, the new
                // one passes immediately. One reload is enough; a second
                // rotation inside it is bounded by the TTL as before.
                if (attempt == 1)
                    return Matches(stampClaim, stamp);
            }
        }

        private static bool Matches(string stampClaim, string? currentStamp) =>
            currentStamp is not null
            && string.Equals(stampClaim, currentStamp, StringComparison.Ordinal);

        private void Store(string userId, Entry entry)
        {
            if (!_entries.ContainsKey(userId) && _entries.Count >= _maxEntries)
                Prune();
            _entries[userId] = entry;
        }

        // Bounded memory under an account-creation or token-spray loop.
        // One pass, only when full and under a lock so parallel stores do
        // not sweep repeatedly: expired entries go, and if that is not
        // enough room the soonest-to-expire go too, down to 90% so the
        // next stores do not immediately sweep again.
        private void Prune()
        {
            lock (_pruneLock)
            {
                if (_entries.Count < _maxEntries)
                    return;

                var now = _clock();
                var live = new List<(string Key, DateTimeOffset ExpiresAt)>();
                foreach (var (key, entry) in _entries)
                {
                    if (entry.ExpiresAt <= now)
                        _entries.TryRemove(key, out _);
                    else
                        live.Add((key, entry.ExpiresAt));
                }

                var target = _maxEntries * 9 / 10;
                if (_entries.Count <= target)
                    return;

                live.Sort((a, b) => a.ExpiresAt.CompareTo(b.ExpiresAt));
                foreach (var (key, _) in live)
                {
                    if (_entries.Count <= target)
                        break;
                    _entries.TryRemove(key, out _);
                }
            }
        }
    }
}
