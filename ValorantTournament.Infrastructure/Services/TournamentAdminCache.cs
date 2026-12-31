using Microsoft.Extensions.Caching.Memory;

namespace ValorantTournament.Infrastructure.Services
{
    // Cross-request cache for the one authorization fact every
    // tournament-scoped endpoint asks: does this account run this
    // tournament? The per-request dictionaries in TournamentAdminService
    // dedupe inside a request, but a tournament admin opening their
    // bracket, veto and chat pages still paid the same indexed lookup on
    // every call, and so did every ordinary player being refused by the
    // authorization filter.
    //
    // Invalidation is a version stamp, the PublicReadCache pattern:
    // adding or removing a tournament admin (and creating or deleting a
    // tournament, which adds or cascades away admin rows) bumps the
    // version after the write commits, and every key carries the
    // version, so the next check misses and reloads. A loader captures
    // the version BEFORE its query and stores under that version, so a
    // read that raced the write can only orphan its answer under the
    // old version — it can never store a pre-removal "true" where
    // post-removal checks will find it. The 60-second TTL only bounds
    // edits made directly in the database, which no bump can see.
    //
    // Single-instance by design, like the OTP and public-read state
    // (OPS.md): a second instance would keep answering from its own
    // cache for up to the TTL after an admin is added or removed on
    // the first.
    internal static class TournamentAdminCache
    {
        private static long _version;
        private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

        public static long Version => Volatile.Read(ref _version);

        public static void Bump() => Interlocked.Increment(ref _version);

        public static bool TryGet(
            IMemoryCache? cache, long version, int tournamentId, string userId,
            out bool isAdmin)
        {
            isAdmin = false;
            return cache is not null
                && cache.TryGetValue(Key(version, tournamentId, userId), out isAdmin);
        }

        public static void Set(
            IMemoryCache? cache, long version, int tournamentId, string userId,
            bool isAdmin)
        {
            cache?.Set(Key(version, tournamentId, userId), isAdmin, Ttl);
        }

        private static string Key(long version, int tournamentId, string userId) =>
            $"tournament-admin:{version}:{tournamentId}:{userId}";
    }
}
