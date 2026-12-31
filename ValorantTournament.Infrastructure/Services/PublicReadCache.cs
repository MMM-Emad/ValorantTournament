using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using ValorantTournament.Application.DTOs.BracketDTOs;
using ValorantTournament.Application.DTOs.MapDTOs;
using ValorantTournament.Application.DTOs.MatchDTOs;
using ValorantTournament.Application.DTOs.TeamDTOs;
using ValorantTournament.Application.DTOs.TournamentDTOs;

namespace ValorantTournament.Infrastructure.Services
{
    // Short-lived cache for the public read endpoints (tournament list,
    // bracket, standings, team list, active maps). On a match day almost
    // every visitor asks for the same payload, so a 15-second entry turns
    // a thousand identical SQL round trips into one.
    //
    // This owns a dedicated MemoryCache instead of riding the shared
    // IMemoryCache (which also holds OTP state): the shared cache has no
    // size limit, so a burst of distinct public keys — tournament ids,
    // slugs, statuses are all caller-supplied — could grow it without
    // bound and squeeze everything else in it. Here SizeLimit caps the
    // total estimated bytes and compaction evicts the coldest entries;
    // failures (not-found / unknown status) are never stored at all, so
    // probing invented slugs and ids cannot fill it either.
    //
    // Invalidation is eviction, not a version stamp: keys are stable
    // ("bracket:5:public"), every entry carries a CancellationChangeToken
    // from the current generation, and Bump() cancels that generation, so
    // the entries are actually removed instead of being orphaned under an
    // old version until their TTL. AppDbContext bumps only after a save
    // touching tournament-shaped data has committed (see its pending-dirty
    // flag), so the first read after any result/veto/bracket/team
    // mutation misses and reloads — live refetches after a SignalR
    // MatchChanged never see a stale bracket. Auth writes (refresh-token
    // rotation on every login) deliberately do not bump it.
    //
    // Single-instance by design, like the OTP and rate-limit state: a
    // second instance would hold its own cache and could serve up to
    // TTL-stale reads after a write on the other.
    //
    // READ-ONLY CONTRACT: the cached DTO is the SAME object handed to
    // every request until it expires. Callers must never mutate it
    // (result.X = ... would pollute the cache for every visitor).
    // Serialize it or copy what you need; do not edit it in place.
    internal static class PublicReadCache
    {
        private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(15);

        // Estimated bytes, matching EstimateSize below. The largest real
        // entries (a 300-team bracket / team list) estimate under a
        // megabyte each and only a handful of keys are hot at once, so
        // 64 MB is headroom, not a target: it exists to bound abuse.
        private static readonly MemoryCache Cache = new(new MemoryCacheOptions
        {
            SizeLimit = 64 * 1024 * 1024,
            ExpirationScanFrequency = TimeSpan.FromSeconds(15),
            CompactionPercentage = 0.25,
        });

        // The current eviction generation. Bump swaps in a fresh source
        // and cancels the old one; entries stored under the old token
        // expire immediately. The old source is deliberately not disposed:
        // a loader that captured its token just before the bump may still
        // build a CancellationChangeToken from it, and registering on a
        // disposed source throws. An undisposed source with no timer is
        // plain garbage once its entries are gone.
        private static CancellationTokenSource _generation = new();
        private static readonly object GenerationLock = new();

        // One loader per key, striped over a fixed table: a thousand
        // simultaneous misses on a cold entry would otherwise all run the
        // same query at once, but a gate dictionary keyed by caller-
        // supplied strings would grow without bound. Stripes are bounded
        // by construction; two unrelated keys sharing a stripe only
        // serialise their (rare, once-per-TTL) loads.
        private static readonly SemaphoreSlim[] Gates =
            Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

        public static void Bump()
        {
            CancellationTokenSource previous;
            lock (GenerationLock)
            {
                previous = _generation;
                _generation = new CancellationTokenSource();
            }
            // Cancel outside the lock: expiration callbacks run inline on
            // this thread and must not queue behind a loader taking it.
            previous.Cancel();
        }

        // shouldCache decides cacheability of the loaded value: null is
        // never stored, and callers pass their DTO's IsSuccess so a
        // not-found / rejected answer is recomputed next time instead of
        // being served for the TTL (a tournament created a second after
        // someone probed its slug must appear immediately).
        public static async Task<T> GetOrCreateAsync<T>(
            string key, Func<Task<T>> factory, Func<T, bool>? shouldCache = null)
        {
            if (Cache.TryGetValue(key, out T? hit) && hit is not null)
                return hit;

            var gate = Gates[(uint)key.GetHashCode() % (uint)Gates.Length];
            await gate.WaitAsync();
            try
            {
                if (Cache.TryGetValue(key, out hit) && hit is not null)
                    return hit;

                // Capture the generation BEFORE loading: if a write
                // commits (and bumps) while the factory runs, the entry
                // is stored under the cancelled token and expires at
                // once, so pre-commit state can never be served to a
                // reader that starts after the commit. This caller still
                // gets its own loaded value, which is correct — it
                // started before the write landed.
                CancellationToken generation;
                lock (GenerationLock)
                    generation = _generation.Token;

                var value = await factory();
                if (value is not null && (shouldCache is null || shouldCache(value)))
                {
                    Cache.Set(key, value, new MemoryCacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = Ttl,
                        Size = EstimateSize(value),
                        ExpirationTokens = { new CancellationChangeToken(generation) },
                    });
                }
                return value;
            }
            finally
            {
                gate.Release();
            }
        }

        // Rough byte estimate per entry so SizeLimit means something:
        // a fixed base plus a per-row allowance for the lists each DTO
        // carries (strings included in the allowance; rules text is the
        // one unbounded string, counted at its real length). Precision
        // does not matter — bounding the total does.
        private static long EstimateSize<T>(T value) => value switch
        {
            MapListResponseDTO maps => 1024 + maps.Maps.Count * 256L,
            MatchListResponseDTO matches => 1024 + matches.Matches.Sum(
                m => 512L + m.Maps.Count * 256L),
            TeamListResponseDTO teams => 1024 + teams.Teams.Sum(
                t => 512L + t.Members.Count * 256L),
            BracketResponseDTO bracket => 1024 + BracketMatches(bracket) * 768L,
            StandingsResponseDTO standings => 1024 + standings.Standings.Count * 256L,
            TournamentListResponseDTO tournaments => 1024 + tournaments.Tournaments.Sum(
                t => 512L + (t.Rules?.Length ?? 0) * 2L),
            TournamentResponseDTO tournament => 1024 + 512L
                + (tournament.Tournament?.Rules?.Length ?? 0) * 2L,
            _ => 4096,
        };

        private static int BracketMatches(BracketResponseDTO bracket)
        {
            if (bracket.Bracket is null)
                return 0;
            var rounds = bracket.Bracket.UpperBracket.Concat(bracket.Bracket.LowerBracket);
            return rounds.Sum(r => r.Matches.Count)
                + (bracket.Bracket.GrandFinal is null ? 0 : 1);
        }
    }
}
