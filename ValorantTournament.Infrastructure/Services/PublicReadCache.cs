using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace ValorantTournament.Infrastructure.Services
{
    // Short-lived cache for the public read endpoints (tournament list,
    // bracket, standings, anonymous team list, active maps). On a match
    // day almost every visitor asks for the same payload, so a 15-second
    // entry turns a thousand identical SQL round trips into one.
    //
    // Invalidation is a version stamp, not key tracking: AppDbContext
    // bumps the version whenever a save touches a tournament-shaped
    // entity (tournament, team, member, invite, round, match, map,
    // result log, tournament admin), and every key carries the version,
    // so the first read after any result/veto/bracket/team mutation
    // misses and reloads — live refetches after a SignalR MatchChanged
    // never see a stale bracket. Auth writes (refresh-token rotation on
    // every login) deliberately do not bump it. Entries orphaned by a
    // bump expire on their own within the TTL.
    //
    // Single-instance by design, like the OTP and rate-limit state: a
    // second instance would hold its own cache and its own version, and
    // could serve up to TTL-stale reads after a write on the other.
    //
    // READ-ONLY CONTRACT: the cached DTO is the SAME object handed to
    // every request until it expires. Callers must never mutate it
    // (result.X = ... would pollute the cache for every visitor).
    // Serialize it or copy what you need; do not edit it in place.
    internal static class PublicReadCache
    {
        private static long _version;
        private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(15);
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();

        public static void Bump() => Interlocked.Increment(ref _version);

        public static async Task<T> GetOrCreateAsync<T>(
            IMemoryCache? cache, string key, Func<Task<T>> factory)
        {
            if (cache is null)
                return await factory();

            var versionedKey = $"public:{Volatile.Read(ref _version)}:{key}";
            if (cache.TryGetValue(versionedKey, out T? hit) && hit is not null)
                return hit;

            // One loader per key: a thousand simultaneous misses on a cold
            // entry would otherwise all run the same query at once.
            var gate = Gates.GetOrAdd(versionedKey, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            try
            {
                if (cache.TryGetValue(versionedKey, out hit) && hit is not null)
                    return hit;

                var value = await factory();
                cache.Set(versionedKey, value, Ttl);
                return value;
            }
            finally
            {
                gate.Release();
                // Bound the gate table: keys are per-tournament/status, but
                // version bumps mint new ones. Dropping a gate another
                // waiter holds only costs a duplicate load, never
                // correctness, because the cache check runs again inside.
                if (Gates.Count > 512)
                    Gates.TryRemove(versionedKey, out _);
            }
        }
    }
}
