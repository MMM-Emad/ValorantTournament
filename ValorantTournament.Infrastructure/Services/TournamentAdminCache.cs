using Microsoft.Extensions.Caching.Memory;

namespace ValorantTournament.Infrastructure.Services
{
    // Cross-request cache for the authorization facts every
    // tournament-scoped endpoint asks: does this account run this
    // tournament, and is it a main admin? The per-request dictionaries
    // in TournamentAdminService dedupe inside a request, but a
    // tournament admin opening their bracket, veto and chat pages still
    // paid the same indexed lookups on every call, and so did every
    // ordinary player being refused by the authorization filter — the
    // scoped fact was cached across requests, the main-admin fact was
    // not, so CanManageAsync still hit SQL once per request for almost
    // everybody. Both facts now ride this cache for 60 seconds.
    //
    // Invalidation is a version stamp: adding or removing a tournament
    // admin (and creating or deleting a tournament, which adds or
    // cascades away admin rows, and creating a main admin) bumps the
    // version after the write commits, and every key carries the
    // version, so the next check misses and reloads. A loader captures
    // the version BEFORE its query and stores under that version, so a
    // read that raced the write can only orphan its answer under the
    // old version — it can never store a pre-removal "true" where
    // post-removal checks will find it. There is no endpoint that
    // grants or revokes the main-admin role on an existing account
    // (AddAdmin creates a fresh account), so for that fact the
    // 60-second TTL is what bounds an edit made directly in the
    // database, which no bump can see.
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

        public static bool TryGetMainAdmin(
            IMemoryCache? cache, long version, string userId, out bool isMainAdmin)
        {
            isMainAdmin = false;
            return cache is not null
                && cache.TryGetValue(MainAdminKey(version, userId), out isMainAdmin);
        }

        public static void SetMainAdmin(
            IMemoryCache? cache, long version, string userId, bool isMainAdmin)
        {
            cache?.Set(MainAdminKey(version, userId), isMainAdmin, Ttl);
        }

        private static string Key(long version, int tournamentId, string userId) =>
            $"tournament-admin:{version}:{tournamentId}:{userId}";

        private static string MainAdminKey(long version, string userId) =>
            $"main-admin:{version}:{userId}";
    }
}
