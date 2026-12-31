using Microsoft.EntityFrameworkCore;
using ValorantTournament.Infrastructure.Services;
using ValorantTournament.Application.DTOs.BracketDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class BracketService : IBracketService
    {
        private readonly AppDbContext _context;

        public BracketService(AppDbContext context)
        {
            _context = context;
        }

        public Task<BracketResponseDTO> GetAsync(int tournamentId, bool isAdmin) =>
            // Two variants only: the draft bracket an admin sees and the
            // published one everyone else sees. Any committed write to
            // bracket data evicts the cache, so a live refetch after a
            // result lands never reads a stale bracket.
            PublicReadCache.GetOrCreateAsync(
                $"bracket:{tournamentId}:{(isAdmin ? "admin" : "public")}",
                () => GetCoreAsync(tournamentId, isAdmin),
                result => result.IsSuccess);

        private async Task<BracketResponseDTO> GetCoreAsync(int tournamentId, bool isAdmin)
        {
            var tournament = await _context.Tournaments
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tournamentId);

            if (tournament is null)
                return new BracketResponseDTO { IsSuccess = false, Message = "Tournament not found." };

            if (!isAdmin && tournament.BracketPublishedAt is null)
               return new BracketResponseDTO
               {
                  IsSuccess = true,
                  Message = tournament.BracketGeneratedAt is null
                      ? "The bracket has not been drawn yet."
                      : "The bracket has not been published yet.",
                  Bracket = null
               };

            var rounds = await _context.Rounds
                .AsNoTracking()
                .Where(r => r.TournamentId == tournamentId)
                .OrderBy(r => r.IsLowerBracket)
                .ThenBy(r => r.RoundNumber)
                .ToListAsync();

            var matches = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Maps)
                .Where(m => m.TournamentId == tournamentId)
                .OrderBy(m => m.PositionInRound)
                .ToListAsync();

            // No Include(Tournament)/Include(Round) on the matches query:
            // joining the tournament row (Rules text included) onto every
            // match-map row repeated it thousands of times per request.
            // The tournament and rounds are already loaded once above;
            // attach them in memory for the mapper instead.
            var roundsById = rounds.ToDictionary(r => r.Id);
            foreach (var match in matches)
            {
                match.Tournament = tournament;
                if (roundsById.TryGetValue(match.RoundId, out var round))
                    match.Round = round;
            }

            var (teamNames, withdrawnTeamIds) = await TeamNamesAndWithdrawnAsync(tournamentId);

            var logs = await LatestScoreRowsAsync(tournamentId);

            return new BracketResponseDTO
            {
                IsSuccess = true,
                Message = rounds.Count == 0 ? "Bracket has not been generated yet." : "Bracket loaded.",
                Bracket = BuildDTO(tournament, rounds, matches, teamNames, MatchMapper.LatestScores(logs),
                    withdrawnTeamIds)
            };
        }

        public async Task<BracketResponseDTO> GenerateAsync(int tournamentId, GenerateBracketDTO generateBracketDTO)
        {
            // Serializable from the first read, not from the first write:
            // the checks below (status, registration window, published,
            // pending withdrawal, the registered team list) are the draw's
            // inputs, and reading them outside the transaction let a
            // withdrawal approval land between the read and the build —
            // the leaving team was drawn in, ResolveAsync wrote its
            // forfeit into the unpublished draft, and redraw locked
            // forever. Inside, a racing withdrawal either commits first
            // (and is seen) or waits/conflicts. Early returns dispose the
            // transaction uncommitted.
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            // Exclusive registration lock first: registrations already
            // in flight land, then the team list read below is settled.
            await using var registrationLock = await TournamentRegistrationLockScope
                .BeginAsync(_context, tournamentId, exclusive: true);
            if (!registrationLock.Acquired)
                return new BracketResponseDTO { IsSuccess = false, Message = "The tournament is busy right now, please try again in a moment." };

            // Bracket lock second (fixed order: registration ->
            // bracket -> map-pool -> match-chat): the redraw deletes
            // and rebuilds every match, so a decisive result must not
            // resolve against the half-built bracket.
            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, tournamentId);
            if (!bracketLock.Acquired)
                return new BracketResponseDTO { IsSuccess = false, Message = "The tournament is busy right now, please try again in a moment." };

            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);
            if (tournament is null)
                return new BracketResponseDTO { IsSuccess = false, Message = "Tournament not found." };

            if (tournament.Status == TournamentStatus.Finished)
                return new BracketResponseDTO { IsSuccess = false, Message = "This tournament is already finished." };

            // The draw only happens after registration closes. Drawing while it is still open
            // leaves teams that register afterwards with no place in the bracket.
            var now = DateTime.UtcNow;

            if (tournament.Status == TournamentStatus.Registration &&
                now >= tournament.RegistrationOpenAt &&
                now <= tournament.RegistrationCloseAt)
                return new BracketResponseDTO
                {
                    IsSuccess = false,
                    Message = "Close registration before drawing the bracket."
                };


            if (tournament.BracketPublishedAt is not null)
              return new BracketResponseDTO
              {
                  IsSuccess = false,
                  Message = "The bracket is published, so it can no longer be redrawn."
              };

            // A team waiting on a withdrawal decision is not Registered, so the draw would
            // leave it out — and if the admin then rejects the withdrawal, it is Registered
            // again with no place in the bracket and no way to get one.
            var pendingWithdrawal = await _context.Teams.AnyAsync(t =>
                t.TournamentId == tournamentId && t.Status == TeamStatus.WithdrawalRequested);

            if (pendingWithdrawal)
                return new BracketResponseDTO
                {
                    IsSuccess = false,
                    Message = "A withdrawal is waiting for a decision. Approve or reject it before drawing the bracket."
                };

            var teamIds = await _context.Teams
                .Where(t => t.TournamentId == tournamentId && t.Status == TeamStatus.Registered)
                .Select(t => t.Id)
                .ToListAsync();

            if (teamIds.Count < 2)
                return new BracketResponseDTO
                {
                    IsSuccess = false,
                    Message = "At least two registered teams are needed to draw a bracket."
                };

            var existingRounds = await _context.Rounds
                .AsNoTracking()
                .Where(r => r.TournamentId == tournamentId)
                .ToListAsync();

            // Exclusive map-pool lock third (registration -> bracket ->
            // map-pool; veto starts and pool edits take only the
            // map-pool lock, so nothing inverts it) — but only on a
            // redraw. A redraw deletes every match, and VetoSession
            // cascades from Match: without this, a veto start could
            // land between the veto-existence check below and the
            // commit, and its new session would be cascade-deleted
            // with the old match — the captain was told the veto
            // started, then it is gone. Starts hold the lock Shared,
            // so this waits for in-flight starts (the check then sees
            // their sessions and refuses) and blocks new ones until
            // the redraw commits.
            // A first draw needs none of it: no match exists yet for a
            // veto to start on, the bracket lock above serialises
            // draws against each other, and the new matches are
            // invisible until this transaction commits — so the draw
            // no longer queues behind (or blocks) every veto start
            // and pool edit site-wide. existingRounds is read under
            // the registration + bracket locks, so no other draw can
            // have created rounds between that read and here.
            MapPoolLockScope? poolLock = null;
            if (existingRounds.Count > 0)
            {
                poolLock = await MapPoolLockScope
                    .BeginAsync(_context, exclusive: true);
                if (!poolLock.Acquired)
                {
                    await poolLock.DisposeAsync();
                    return new BracketResponseDTO { IsSuccess = false, Message = "Vetoes are starting right now. Try again in a moment." };
                }
            }
            await using var poolLockScope = poolLock;

            // A redraw rebuilds every round/match; carry the schedule over
            // by side + round + position instead of silently erasing it.
            var carriedRoundTimes = existingRounds
                .Where(r => r.ScheduledAt is not null)
                .ToDictionary(r => (r.IsLowerBracket, r.RoundNumber), r => r.ScheduledAt);
            var carriedMatchTimes = new Dictionary<(bool, int, int), DateTime?>();

            // Everything below writes: the old bracket is torn down and the new one built over about
            // ten saves. In the transaction above, a failure halfway leaves the old bracket in place
            // instead of half a new one.

            if (existingRounds.Count > 0)
            {
                if (!generateBracketDTO.Regenerate)
                    return new BracketResponseDTO { IsSuccess = false, Message = "The bracket has already been generated." };

                // Redrawing deletes every match, so anything a match already holds goes
                // with it. A finished match was the only thing checked, which let a redraw
                // silently wipe an entered map result in an unfinished series, a completed
                // veto, the match chat with its result screenshots, and the result history.
                var atRisk = new List<string>();

                if (await _context.Matches.AnyAsync(m =>
                        m.TournamentId == tournamentId &&
                        (m.Status == MatchStatus.Done || m.Status == MatchStatus.Forfeit)))
                    atRisk.Add("played matches");

                if (await _context.MatchMaps.AnyAsync(m =>
                        m.Match.TournamentId == tournamentId && m.ResultEnteredAt != null))
                    atRisk.Add("entered map results");

                if (await _context.VetoSessions.AnyAsync(s => s.Match.TournamentId == tournamentId))
                    atRisk.Add("map vetoes");

                if (await _context.MatchRooms.AnyAsync(r =>
                        r.Match.TournamentId == tournamentId && r.Messages.Any()))
                    atRisk.Add("match chat");

                if (await _context.MatchResultLogs.AnyAsync(l => l.Match.TournamentId == tournamentId))
                    atRisk.Add("result history");

                if (atRisk.Count > 0)
                {
                    // A veto on its own is recoverable: resetting it clears the block.
                    var hint = atRisk.Count == 1 && atRisk[0] == "map vetoes"
                        ? " Reset the veto first if you still want to redraw."
                        : string.Empty;
                    return new BracketResponseDTO
                    {
                        IsSuccess = false,
                        Message = $"Redrawing would delete {string.Join(", ", atRisk)}, so the bracket can no longer be redrawn.{hint}"
                    };
                }

                // Carried match times by side + round + position, projected
                // instead of loading every old match tracked.
                var timedMatches = await _context.Matches
                    .AsNoTracking()
                    .Where(m => m.TournamentId == tournamentId && m.ScheduledAt != null)
                    .Select(m => new
                    {
                        m.Round!.IsLowerBracket,
                        m.Round.RoundNumber,
                        m.PositionInRound,
                        m.ScheduledAt
                    })
                    .ToListAsync();

                foreach (var old in timedMatches)
                    carriedMatchTimes[(old.IsLowerBracket, old.RoundNumber, old.PositionInRound)] =
                        old.ScheduledAt;

                // Matches point at their rounds with a Restrict FK, and at
                // each other, so the links are cleared first, then the
                // matches (dependents cascade), then the rounds — three
                // set-based statements instead of tracking ~1,022 matches
                // through two saves. Still inside the serializable
                // transaction, so a failure leaves the old bracket intact.
                await _context.Matches
                    .Where(m => m.TournamentId == tournamentId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(m => m.NextMatchId, (int?)null)
                        .SetProperty(m => m.LoserNextMatchId, (int?)null));
                await _context.Matches
                    .Where(m => m.TournamentId == tournamentId)
                    .ExecuteDeleteAsync();
                await _context.Rounds
                    .Where(r => r.TournamentId == tournamentId)
                    .ExecuteDeleteAsync();
                // Set-based deletes bypass SaveChanges, so the context
                // cannot see them: mark the public data dirty by hand.
                // Still inside the transaction, so the eviction waits
                // for the commit like every other write here.
                _context.MarkPublicDataDirty();
            }

            DateTime? CarriedRound(bool lower, int number) =>
                carriedRoundTimes.TryGetValue((lower, number), out var t) ? t : null;
            DateTime? CarriedMatch(bool lower, int number, int position) =>
                carriedMatchTimes.TryGetValue((lower, number, position), out var t) ? t : null;

            var random = Random.Shared;
            var shuffled = teamIds.OrderBy(_ => random.Next()).ToList();

            int size = 2;
            while (size < shuffled.Count) size *= 2;

            int upperRoundCount = 0;
            for (int teams = size; teams >= 2; teams /= 2) upperRoundCount++;

            bool hasLower = tournament.HasLowerBracket && size >= 4;

            var upperRounds = new List<(Round Round, List<Match> Matches)>();
            var lowerRounds = new List<(Round Round, List<Match> Matches, bool IsMixed)>();
            var lowerFedFromUpperRound = new List<int>();

            // ---- upper bracket rounds ----
            int teamsLeft = size;
            for (int number = 1; number <= upperRoundCount; number++)
            {
                bool isFinal = teamsLeft == 2;
                var round = new Round
                {
                    TournamentId = tournamentId,
                    RoundNumber = number,
                    IsLowerBracket = false,
                    Name = UpperRoundName(teamsLeft, isFinal, hasLower),
                    BestOf = BestOfFor(teamsLeft, isFinal, hasLower, false),
                    ScheduledAt = CarriedRound(false, number)
                };

                var roundMatches = new List<Match>();
                int matchCount = teamsLeft / 2;
                for (int position = 1; position <= matchCount; position++)
                {
                    var match = new Match
                    {
                        TournamentId = tournamentId,
                        PositionInRound = position,
                        BestOf = round.BestOf,
                        Status = MatchStatus.Scheduled,
                        ScheduledAt = CarriedMatch(false, number, position)
                    };
                    round.Matches.Add(match);
                    roundMatches.Add(match);
                }
                _context.Rounds.Add(round);

                upperRounds.Add((round, roundMatches));
                teamsLeft /= 2;
            }

            // ---- lower bracket rounds ----
            if (hasLower)
            {
                int lowerNumber = 1;
                int previousCount = size / 4;

                var firstRound = new Round
                {
                    TournamentId = tournamentId,
                    RoundNumber = lowerNumber,
                    IsLowerBracket = true,
                    Name = "Lower Round 1",
                    BestOf = 1,
                    ScheduledAt = CarriedRound(true, lowerNumber)
                };
                var firstMatches = new List<Match>();
                for (int position = 1; position <= previousCount; position++)
                {
                    var match = new Match
                    {
                        TournamentId = tournamentId,
                        PositionInRound = position,
                        BestOf = 1,
                        Status = MatchStatus.Scheduled,
                        ScheduledAt = CarriedMatch(true, lowerNumber, position)
                    };
                    firstRound.Matches.Add(match);
                    firstMatches.Add(match);
                }
                _context.Rounds.Add(firstRound);
                lowerRounds.Add((firstRound, firstMatches, false));
                lowerFedFromUpperRound.Add(0);

                int upperRoundNumber = 2;
                bool mixed = true;

                while (true)
                {
                    lowerNumber++;
                    int count = mixed ? previousCount : previousCount / 2;
                    bool isLowerFinal = mixed && upperRoundNumber == upperRoundCount;

                    var round = new Round
                    {
                        TournamentId = tournamentId,
                        RoundNumber = lowerNumber,
                        IsLowerBracket = true,
                        Name = isLowerFinal ? "Lower Final" : $"Lower Round {lowerNumber}",
                        BestOf = isLowerFinal ? 3 : 1,
                        ScheduledAt = CarriedRound(true, lowerNumber)
                    };
                    var roundMatches = new List<Match>();
                    for (int position = 1; position <= count; position++)
                    {
                        var match = new Match
                        {
                            TournamentId = tournamentId,
                            PositionInRound = position,
                            BestOf = round.BestOf,
                            Status = MatchStatus.Scheduled,
                            ScheduledAt = CarriedMatch(true, lowerNumber, position)
                        };
                        round.Matches.Add(match);
                        roundMatches.Add(match);
                    }
                    _context.Rounds.Add(round);
                    lowerRounds.Add((round, roundMatches, mixed));
                    lowerFedFromUpperRound.Add(mixed ? upperRoundNumber : 0);

                    if (isLowerFinal)
                        break;

                    previousCount = count;
                    if (mixed) { upperRoundNumber++; mixed = false; }
                    else mixed = true;
                }
            }

            // ---- grand final ----
            Match? grandFinal = null;
            if (hasLower)
            {
                var finalRound = new Round
                {
                    TournamentId = tournamentId,
                    RoundNumber = upperRoundCount + 1,
                    IsLowerBracket = false,
                    Name = "Grand Final",
                    BestOf = 5,
                    ScheduledAt = CarriedRound(false, upperRoundCount + 1)
                };
                grandFinal = new Match
                {
                    TournamentId = tournamentId,
                    PositionInRound = 1,
                    BestOf = 5,
                    Status = MatchStatus.Scheduled,
                    ScheduledAt = CarriedMatch(false, upperRoundCount + 1, 1)
                };
                finalRound.Matches.Add(grandFinal);
                _context.Rounds.Add(finalRound);
            }

            // One graph insert for every round and match (EF orders the
            // inserts and fixes up RoundId), instead of two saves per
            // round — 55 saves / ~90-175 round trips inside the
            // serializable transaction on a 300-team draw. Ids exist
            // after this, so seeding and wiring below are unchanged.
            await _context.SaveChangesAsync();

            // ---- seed the first upper round ----
            var firstUpper = upperRounds[0].Matches;
            int byes = size - shuffled.Count;
            // Spread the byes over the pairs that feed one second-round
            // match ({0,1}, {2,3}, ...) before doubling any pair up: two
            // byes in one pair hand a team a second free pass in the lower
            // bracket while another pair plays twice. Only when there are
            // more byes than pairs does a pair take a second one.
            var shuffledSlots = Enumerable.Range(0, firstUpper.Count)
                .OrderBy(_ => random.Next())
                .ToList();
            var byeSlots = new HashSet<int>();
            foreach (var slot in shuffledSlots)
            {
                if (byeSlots.Count == byes) break;
                if (!byeSlots.Contains(slot ^ 1)) byeSlots.Add(slot);
            }
            foreach (var slot in shuffledSlots)
            {
                if (byeSlots.Count == byes) break;
                byeSlots.Add(slot);
            }

            var pool = new Queue<int>(shuffled);
            for (int i = 0; i < firstUpper.Count; i++)
            {
                var match = firstUpper[i];
                if (pool.Count > 0) match.TeamAId = pool.Dequeue();
                if (!byeSlots.Contains(i) && pool.Count > 0) match.TeamBId = pool.Dequeue();
            }

            // ---- wire winners and losers forward ----
            for (int r = 0; r < upperRounds.Count; r++)
            {
                var matches = upperRounds[r].Matches;
                for (int m = 0; m < matches.Count; m++)
                {
                    var match = matches[m];

                    if (r + 1 < upperRounds.Count)
                        match.NextMatchId = upperRounds[r + 1].Matches[m / 2].Id;
                    else if (grandFinal is not null)
                        match.NextMatchId = grandFinal.Id;

                    if (!hasLower) continue;

                    if (r == 0)
                    {
                        match.LoserNextMatchId = lowerRounds[0].Matches[m / 2].Id;
                    }
                    else if (r + 1 < upperRounds.Count)
                    {
                        int targetIndex = lowerFedFromUpperRound.IndexOf(r + 1);
                        var targetMatches = lowerRounds[targetIndex].Matches;
                        // Cross-seed alternate mixed rounds: dropping loser
                        // m straight into lower match m can pair it with the
                        // team it just beat a round earlier (that team won
                        // its lower match in the same slot). Reversing the
                        // order on alternate drops keeps the halves apart
                        // for as long as the bracket allows.
                        int target = r % 2 == 1 ? targetMatches.Count - 1 - m : m;
                        match.LoserNextMatchId = targetMatches[target].Id;
                    }
                    else
                    {
                        match.LoserNextMatchId = lowerRounds[^1].Matches[0].Id;
                    }
                }
            }

            for (int k = 0; k < lowerRounds.Count; k++)
            {
                var matches = lowerRounds[k].Matches;
                for (int m = 0; m < matches.Count; m++)
                {
                    var match = matches[m];
                    if (k + 1 < lowerRounds.Count)
                    {
                        int nextIndex = lowerRounds[k + 1].IsMixed ? m : m / 2;
                        match.NextMatchId = lowerRounds[k + 1].Matches[nextIndex].Id;
                    }
                    else if (grandFinal is not null)
                    {
                        match.NextMatchId = grandFinal.Id;
                    }
                }
            }

            await _context.SaveChangesAsync();

            // ---- resolve the first round byes ----
            await BracketResolver.ResolveAsync(_context, tournamentId);

            tournament.BracketGeneratedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            // The commit evicts the public cache (the saves above
            // touched rounds/matches/tournament); no explicit bump.
            await transaction.CommitAsync();

            var allRounds = await _context.Rounds
                .AsNoTracking()
                .Where(r => r.TournamentId == tournamentId)
                .OrderBy(r => r.IsLowerBracket)
                .ThenBy(r => r.RoundNumber)
                .ToListAsync();

            var allMatches = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Maps)
                .Where(m => m.TournamentId == tournamentId)
                .OrderBy(m => m.PositionInRound)
                .ToListAsync();

            var allRoundsById = allRounds.ToDictionary(r => r.Id);
            foreach (var match in allMatches)
            {
                match.Tournament = tournament;
                if (allRoundsById.TryGetValue(match.RoundId, out var round))
                    match.Round = round;
            }

            var (teamNames, withdrawnTeamIds) = await TeamNamesAndWithdrawnAsync(tournamentId);

            var logs = await LatestScoreRowsAsync(tournamentId);

            return new BracketResponseDTO
            {
                IsSuccess = true,
                Message = "Bracket generated.",
                Bracket = BuildDTO(tournament, allRounds, allMatches, teamNames, MatchMapper.LatestScores(logs),
                    withdrawnTeamIds)
            };
        }

        public async Task<BracketResponseDTO> PublishAsync(int tournamentId, string? actorUserId = null)
        {
            // Serializable against a withdrawal approval racing the publish,
            // from the first read: one of them must see the other's
            // committed state, including the status/published checks below.
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            await using var registrationLock = await TournamentRegistrationLockScope
                .BeginAsync(_context, tournamentId, exclusive: true);
            if (!registrationLock.Acquired)
                return new BracketResponseDTO { IsSuccess = false, Message = "The tournament is busy right now, please try again in a moment." };

            // Bracket lock second: publishing resolves withdrawal
            // forfeits, so it serialises with decisive results.
            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, tournamentId);
            if (!bracketLock.Acquired)
                return new BracketResponseDTO { IsSuccess = false, Message = "The tournament is busy right now, please try again in a moment." };

            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);

            if (tournament is null)
                return new BracketResponseDTO { IsSuccess = false, Message = "Tournament not found." };

            if (tournament.Status == TournamentStatus.Finished)
                return new BracketResponseDTO { IsSuccess = false, Message = "This tournament is already finished." };

            if (tournament.BracketPublishedAt is not null)
                return new BracketResponseDTO { IsSuccess = false, Message = "The bracket is already published." };

            var hasRounds = await _context.Rounds.AnyAsync(r => r.TournamentId == tournamentId);

            if (!hasRounds)
                return new BracketResponseDTO { IsSuccess = false, Message = "Draw the bracket before publishing it." };

            // Publishing is the moment play starts, so it is also the moment a team
            // that withdrew while the bracket was still a draft actually loses its
            // matches: approving the withdrawal deliberately resolved nothing then,
            // so the admin could still redraw without it. One transaction, so a
            // failure cannot leave a published bracket with the withdrawal unplayed.

            // Completeness safety net: a team that became Registered while
            // the draw was being made must not be published out of existence.
            var bracketMatches = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == tournamentId)
                .Select(m => new { m.TeamAId, m.TeamBId })
                .ToListAsync();
            // Nulls filtered out: a bye slot's null inside the NOT IN
            // below makes SQL answer UNKNOWN for every team, so the
            // completeness check silently never found a missing team.
            var inBracket = bracketMatches
                .SelectMany(m => new[] { m.TeamAId, m.TeamBId })
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .ToList();
            var missing = await _context.Teams
                .Where(t => t.TournamentId == tournamentId
                    && t.Status == TeamStatus.Registered
                    && !inBracket.Contains(t.Id))
                .Select(t => t.Name)
                .ToListAsync();
            if (missing.Count > 0)
                return new BracketResponseDTO
                {
                    IsSuccess = false,
                    Message = "These registered teams are not in the bracket: " +
                              string.Join(", ", missing) + ". Redraw before publishing."
                };

            tournament.BracketPublishedAt = DateTime.UtcNow;

            // Without this the tournament still says Registration while matches are
            // being played, until the first result happens to sync it.
            if (tournament.Status is TournamentStatus.Draft or TournamentStatus.Registration)
                tournament.Status = TournamentStatus.Running;

            await _context.SaveChangesAsync();
            // With the actor, a withdrawal forfeit resolved here writes its
            // result log and shows as a sweep instead of 0-0.
            await BracketResolver.ResolveAsync(_context, tournamentId, actorUserId);

            // A two-team bracket whose one side withdrew is over the moment it is
            // published; say so instead of leaving it Running with no matches left.
            if (await BracketResolver.AllMatchesFinishedAsync(_context, tournamentId))
            {
                tournament.Status = TournamentStatus.Finished;
                await _context.SaveChangesAsync();
            }

            await transaction.CommitAsync();

            var published = await GetAsync(tournamentId, isAdmin: true);
            // Fresh wrapper, not the cached response object itself:
            // GetAsync hands out a shared cached DTO, and stamping the
            // publish message onto it would show "Bracket published."
            // on every later bracket read until the entry expired.
            return new BracketResponseDTO
            {
                IsSuccess = published.IsSuccess,
                Message = "Bracket published.",
                Bracket = published.Bracket,
            };
        }

        public async Task<BracketResponseDTO> SetRoundTimeAsync(int roundId, SetRoundTimeDTO setRoundTimeDTO)
        {
            var round = await _context.Rounds.FirstOrDefaultAsync(r => r.Id == roundId);
            if (round is null)
                return new BracketResponseDTO { IsSuccess = false, Message = "Round not found." };

            // Only the round's own time moves. Matches without an override
            // inherit it (MatchSchedule reads round time when the match has
            // none); a match the admin timed individually keeps its time,
            // finished ones included, instead of being silently overwritten.
            round.ScheduledAt = setRoundTimeDTO.ScheduledAt;

            await _context.SaveChangesAsync();

            var result = await GetAsync(round.TournamentId, isAdmin: true);
            // Fresh wrapper, not the cached response object itself:
            // GetAsync hands out a shared cached DTO, and stamping
            // the affected ids onto it would leak them into every
            // later bracket read.
            return new BracketResponseDTO
            {
                IsSuccess = result.IsSuccess,
                Message = result.Message,
                Bracket = result.Bracket,
                AffectedMatchIds = await _context.Matches
                    .AsNoTracking()
                    .Where(m => m.RoundId == roundId)
                    .Select(m => m.Id)
                    .ToListAsync()
            };
        }

        public Task<StandingsResponseDTO> GetStandingsAsync(int tournamentId) =>
            PublicReadCache.GetOrCreateAsync($"standings:{tournamentId}",
                () => GetStandingsCoreAsync(tournamentId),
                result => result.IsSuccess);

        private async Task<StandingsResponseDTO> GetStandingsCoreAsync(int tournamentId)
        {
            var tournament = await _context.Tournaments
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tournamentId);

            if (tournament is null)
                return new StandingsResponseDTO { IsSuccess = false, Message = "Tournament not found." };

            // Same rule as the bracket and the match list: results and team names stay private until
            // the draw is announced, otherwise the standings leak it before the admin publishes.
            if (tournament.BracketPublishedAt is null)
                return new StandingsResponseDTO { IsSuccess = false, Message = "The bracket has not been published yet." };

            var teams = await _context.Teams
                .AsNoTracking()
                .Where(t => t.TournamentId == tournamentId && t.Status != TeamStatus.Incomplete)
                .OrderBy(t => t.Name)
                .ToListAsync();

            var matches = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == tournamentId)
                .ToListAsync();

            var scores = MatchMapper.LatestScores(await LatestScoreRowsAsync(tournamentId));
            var rows = teams.ToDictionary(t => t.Id, t => new StandingRowDTO
            {
                TeamId = t.Id,
                TeamName = t.Name,
                Status = t.Status.ToString()
            });

            foreach (var match in matches)
            {
                if (match.Status is not (MatchStatus.Done or MatchStatus.Forfeit)) continue;
                if (match.WinnerTeamId is null || match.TeamAId is null || match.TeamBId is null) continue;

                var loserId = match.WinnerTeamId == match.TeamAId ? match.TeamBId.Value : match.TeamAId.Value;

                if (rows.TryGetValue(match.WinnerTeamId.Value, out var winner))
                {
                    winner.Played++;
                    winner.Wins++;
                }
                if (rows.TryGetValue(loserId, out var loser))
                {
                    loser.Played++;
                    loser.Losses++;
                }

                if (scores.TryGetValue(match.Id, out var score))
                {
                    bool winnerIsTeamA = match.WinnerTeamId == match.TeamAId;
                    int winnerMaps = winnerIsTeamA ? score.TeamAScore : score.TeamBScore;
                    int loserMaps = winnerIsTeamA ? score.TeamBScore : score.TeamAScore;

                    if (rows.TryGetValue(match.WinnerTeamId.Value, out var w))
                    {
                        w.MapWins += winnerMaps;
                        w.MapLosses += loserMaps;
                    }
                    if (rows.TryGetValue(loserId, out var l))
                    {
                        l.MapWins += loserMaps;
                        l.MapLosses += winnerMaps;
                    }
                }
            }

            foreach (var row in rows.Values)
                row.MapDiff = row.MapWins - row.MapLosses;

            return new StandingsResponseDTO
            {
                IsSuccess = true,
                Message = "Standings loaded.",
                Standings = rows.Values
                    .OrderByDescending(r => r.Wins)
                    .ThenByDescending(r => r.MapDiff)
                    .ThenBy(r => r.TeamName)
                    .ToList()
            };
        }

        private static string UpperRoundName(int teamsLeft, bool isFinal, bool hasLower) => teamsLeft switch
        {
            2 => hasLower ? "Winners Final" : "Final",
            4 => "Semifinals",
            8 => "Quarterfinals",
            16 => "Round of 16",
            32 => "Round of 32",
            _ => $"Round of {teamsLeft}"
        };

        private static int BestOfFor(int teamsLeft, bool isFinal, bool hasLower, bool isLowerBracket)
        {
            if (isLowerBracket) return isFinal ? 3 : 1;
            if (isFinal) return hasLower ? 3 : 5;
            if (teamsLeft <= 4) return 3;
            return 1;
        }

        // Team names and the withdrawn set in one small projection
        // instead of two queries.
        private async Task<(Dictionary<int, string> Names, HashSet<int> Withdrawn)>
            TeamNamesAndWithdrawnAsync(int tournamentId)
        {
            var rows = await _context.Teams
                .AsNoTracking()
                .Where(t => t.TournamentId == tournamentId)
                .Select(t => new { t.Id, t.Name, t.Status })
                .ToListAsync();
            return (rows.ToDictionary(t => t.Id, t => t.Name),
                rows.Where(t => t.Status == TeamStatus.Withdrawn).Select(t => t.Id).ToHashSet());
        }

        private async Task<List<(int MatchId, int TeamAScore, int TeamBScore, DateTime CreatedAt, int Id)>>
            LatestScoreRowsAsync(int tournamentId)
        {
            var rows = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.Match!.TournamentId == tournamentId)
                .Select(l => new { l.MatchId, l.TeamAScore, l.TeamBScore, l.CreatedAt, l.Id })
                .ToListAsync();
            return rows.Select(l => (l.MatchId, l.TeamAScore, l.TeamBScore, l.CreatedAt, l.Id)).ToList();
        }

        private static BracketDTO BuildDTO(
            Tournament tournament,
            List<Round> rounds,
            List<Match> matches,
            Dictionary<int, string> teamNames,
            Dictionary<int, (int TeamAScore, int TeamBScore)> scores,
            IReadOnlySet<int> withdrawnTeamIds)
        {
            var locked = MatchMapper.LockedMatches(matches, withdrawnTeamIds);

            var roundDtos = rounds.Select(r => new BracketRoundDTO
            {
                Id = r.Id,
                RoundNumber = r.RoundNumber,
                Name = r.Name,
                IsLowerBracket = r.IsLowerBracket,
                BestOf = r.BestOf,
                ScheduledAt = r.ScheduledAt,
                Matches = matches
                    .Where(m => m.RoundId == r.Id)
                    .OrderBy(m => m.PositionInRound)
                    .Select(m => MatchMapper.ToDTO(m, teamNames, scores, locked, withdrawnTeamIds))
                    .ToList()
            }).ToList();

            // Only a double-elimination bracket has a grand final of its own. In single
            // elimination the last upper round is just the final.
            bool hasLower = rounds.Any(r => r.IsLowerBracket);
            var grandFinalRound = hasLower
                ? rounds.FirstOrDefault(r => !r.IsLowerBracket && r.Name == "Grand Final")
                : null;

            return new BracketDTO
            {
                TournamentId = tournament.Id,
                TournamentName = tournament.Name,
                HasLowerBracket = hasLower,
                BracketGeneratedAt = tournament.BracketGeneratedAt,
                BracketPublishedAt = tournament.BracketPublishedAt,
                TeamCount = matches
                    .SelectMany(m => new[] { m.TeamAId, m.TeamBId })
                    .Where(id => id is not null)
                    .Distinct()
                    .Count(),
                UpperBracket = roundDtos
                    .Where(r => !r.IsLowerBracket && (grandFinalRound is null || r.Id != grandFinalRound.Id))
                    .ToList(),
                LowerBracket = roundDtos.Where(r => r.IsLowerBracket).ToList(),
                GrandFinal = grandFinalRound is null
                    ? null
                    : roundDtos.First(r => r.Id == grandFinalRound.Id).Matches.FirstOrDefault(),
                GrandFinalRoundId = grandFinalRound?.Id,
                GrandFinalRoundScheduledAt = grandFinalRound?.ScheduledAt

            };
        }
    }

}
