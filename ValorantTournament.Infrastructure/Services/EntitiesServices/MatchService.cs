using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValorantTournament.Infrastructure.Services;
using ValorantTournament.Application.DTOs.MatchDTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class MatchService : IMatchService
    {
        // Real overtimes stop nowhere near this. It exists so one extra digit in a score box
        // cannot go in as a 500-0 map and poison the map differential in the standings.
        private const int MaxMapScore = 30;
        private readonly AppDbContext _context;
        private readonly ILogger<MatchService> _logger;
        private readonly ISaveFileService? _files;

        // files is optional only as a test seam (the local suite builds
        // this service without Cloudinary); DI always supplies it, and
        // revert cleanup logs the ids it could not delete without it.
        public MatchService(AppDbContext context, ILogger<MatchService> logger,
            ISaveFileService? files = null)
        {
            _context = context;
            _logger = logger;
            _files = files;
        }

        public Task<MatchListResponseDTO> GetByTournamentAsync(int tournamentId, bool isAdmin) =>
            PublicReadCache.GetOrCreateAsync(
                $"matches:{tournamentId}:{(isAdmin ? "admin" : "public")}",
                () => GetByTournamentCoreAsync(tournamentId, isAdmin),
                result => result.IsSuccess);

        private async Task<MatchListResponseDTO> GetByTournamentCoreAsync(int tournamentId, bool isAdmin)
        {
            // Name/slug/published once, up front: it settles the
            // not-found and unpublished answers and is attached to the
            // matches below. A missing tournament is a failure (like
            // the bracket/standings/team lists), not a successful empty
            // list — otherwise probing invented ids would fill the
            // public cache with empty successes.
            var tournament = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Id == tournamentId)
                .Select(t => new Tournament
                {
                    Id = t.Id,
                    Name = t.Name,
                    Slug = t.Slug,
                    BracketPublishedAt = t.BracketPublishedAt
                })
                .FirstOrDefaultAsync();
            if (tournament is null)
                return new MatchListResponseDTO
                {
                    IsSuccess = false,
                    Message = "Tournament not found.",
                    Matches = new List<MatchDTO>()
                };

            if (!isAdmin && tournament.BracketPublishedAt is null)
                return new MatchListResponseDTO
                {
                    IsSuccess = true,
                    Message = "The bracket has not been published yet.",
                    Matches = new List<MatchDTO>()
                };

            // Maps only: Include(Tournament) joined the tournament row
            // (Rules text included) onto every match-map row, repeating
            // it thousands of times per request. Tournament name/slug
            // and the rounds load once and attach in memory.
            var matches = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Maps)
                .Where(m => m.TournamentId == tournamentId)
                .OrderBy(m => m.Round!.IsLowerBracket)
                .ThenBy(m => m.Round!.RoundNumber)
                .ThenBy(m => m.PositionInRound)
                .ToListAsync();

            if (matches.Count == 0)
                return new MatchListResponseDTO { IsSuccess = true, Message = "No matches yet." };

            var roundsById = await _context.Rounds
                .AsNoTracking()
                .Where(r => r.TournamentId == tournamentId)
                .ToDictionaryAsync(r => r.Id);
            foreach (var match in matches)
            {
                match.Tournament = tournament;
                if (roundsById.TryGetValue(match.RoundId, out var round))
                    match.Round = round;
            }

            var teamRows = await _context.Teams
                .AsNoTracking()
                .Where(t => t.TournamentId == tournamentId)
                .Select(t => new { t.Id, t.Name, t.Status })
                .ToListAsync();
            var teamNames = teamRows.ToDictionary(t => t.Id, t => t.Name);
            var withdrawnTeamIds = teamRows
                .Where(t => t.Status == TeamStatus.Withdrawn)
                .Select(t => t.Id)
                .ToHashSet();

            var logRows = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.Match!.TournamentId == tournamentId)
                .Select(l => new { l.MatchId, l.TeamAScore, l.TeamBScore, l.CreatedAt, l.Id })
                .ToListAsync();

            var scores = MatchMapper.LatestScores(
                logRows.Select(l => (l.MatchId, l.TeamAScore, l.TeamBScore, l.CreatedAt, l.Id)));
            var locked = MatchMapper.LockedMatches(matches, withdrawnTeamIds);

            return new MatchListResponseDTO
            {
                IsSuccess = true,
                Message = "Matches loaded.",
                Matches = matches.Select(m => MatchMapper.ToDTO(m, teamNames, scores, locked, withdrawnTeamIds)).ToList()
            };
        }

        public async Task<MatchResponseDTO> GetByIdAsync(int matchId, bool isAdmin)
        {
            var match = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Maps)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            // Name/slug/published only, not the whole tournament row
            // with its Rules text, on an endpoint hit every veto step.
            match.Tournament = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Id == match.TournamentId)
                .Select(t => new Tournament
                {
                    Id = t.Id,
                    Name = t.Name,
                    Slug = t.Slug,
                    BracketPublishedAt = t.BracketPublishedAt
                })
                .FirstOrDefaultAsync() ?? null!;
            match.Round = await _context.Rounds
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == match.RoundId) ?? null!;

            if (!isAdmin && match.Tournament is not null && match.Tournament.BracketPublishedAt is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "The bracket has not been published yet." };

            // Only the names this DTO shows (both teams and the winner),
            // not every team in the tournament.
            var nameIds = new[] { match.TeamAId, match.TeamBId, match.WinnerTeamId }
                .Where(id => id is not null)
                .Select(id => id!.Value)
                .Distinct()
                .ToList();
            var teamRows = await _context.Teams
                .AsNoTracking()
                .Where(t => nameIds.Contains(t.Id))
                .Select(t => new { t.Id, t.Name, t.CaptainUserId })
                .ToListAsync();
            var teamNames = teamRows.ToDictionary(t => t.Id, t => t.Name);
            var captainUserIds = teamRows.ToDictionary(t => t.Id, t => t.CaptainUserId);

            var logs = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.MatchId == match.Id)
                .ToListAsync();

            var withdrawnTeamIds = await WithdrawnTeamIdsAsync(match.TournamentId);

            // ResultLocked/CanRevert only mean anything once this match is
            // decided, and this endpoint is hit on every veto step, so the
            // bracket-wide lock walk only runs then — over a projection of
            // ids/links/status, not every match with its maps loaded.
            // HasEnteredMap reads TeamAScore, not ResultEnteredAt:
            // the two are set together on entry and cleared together
            // on forfeit/revert/removal, so they are equivalent, and
            // TeamAScore rides the covering (MatchId, MapNumber)
            // index while ResultEnteredAt would key-lookup per map.
            var locked = new HashSet<int>();
            if (match.Status is MatchStatus.Done or MatchStatus.Forfeit)
            {
                var links = await _context.Matches
                    .AsNoTracking()
                    .Where(m => m.TournamentId == match.TournamentId)
                    .Select(m => new
                    {
                        m.Id,
                        m.Status,
                        m.TeamAId,
                        m.TeamBId,
                        m.WinnerTeamId,
                        m.NextMatchId,
                        m.LoserNextMatchId,
                        HasEnteredMap = m.Maps.Any(map => map.TeamAScore != null)
                    })
                    .ToListAsync();

                var stubs = links.Select(l => new Match
                {
                    Id = l.Id,
                    Status = l.Status,
                    TeamAId = l.TeamAId,
                    TeamBId = l.TeamBId,
                    WinnerTeamId = l.WinnerTeamId,
                    NextMatchId = l.NextMatchId,
                    LoserNextMatchId = l.LoserNextMatchId,
                    Maps = l.HasEnteredMap
                        ? new List<MatchMap> { new() { TeamAScore = 0, ResultEnteredAt = DateTime.UtcNow } }
                        : new List<MatchMap>()
                }).ToList();

                locked = MatchMapper.LockedMatches(stubs, withdrawnTeamIds);
            }

            return new MatchResponseDTO
            {
                IsSuccess = true,
                Message = "Match loaded.",
                Match = MatchMapper.ToDTO(match, teamNames, MatchMapper.LatestScores(logs),
                    locked, withdrawnTeamIds, captainUserIds)
            };
        }

        public async Task<MatchResponseDTO> SetTimeAsync(int matchId, SetMatchTimeDTO setMatchTimeDTO)
        {
            var match = await _context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            match.ScheduledAt = setMatchTimeDTO.ScheduledAt;
            await _context.SaveChangesAsync();

            return await GetByIdAsync(matchId, true);
        }

        public async Task<MatchResponseDTO> EnterMapResultAsync(int matchId, int mapNumber, EnterMapResultDTO enterMapResultDTO, string adminUserId)
        {
            // Bracket lock from the first read (see
            // TournamentBracketLockScope): a deciding map resolves the
            // bracket and may finish the tournament, and two of those
            // racing on snapshots left it Running forever. Non-deciding
            // maps ride the same lock — entries are admin-paced, and
            // deciding which map decides needs the read anyway.
            var tournamentId = await _context.Matches.AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => (int?)m.TournamentId)
                .FirstOrDefaultAsync();
            if (tournamentId is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            await using var transaction = await _context.Database.BeginTransactionAsync();
            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, tournamentId.Value);
            if (!bracketLock.Acquired)
                return new MatchResponseDTO { IsSuccess = false, Message = "Another result is being entered right now, please try again in a moment." };
            _context.ChangeTracker.Clear();

            var match = await _context.Matches
                .Include(m => m.Round)
                .Include(m => m.Maps)
                .Include(m => m.Tournament)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            if (match.Status == MatchStatus.Bye)
                return new MatchResponseDTO { IsSuccess = false, Message = "This match is a bye, there is nothing to play." };

            // Results only exist once the draw is announced. Before that the
            // bracket is still the admin's draft and can be redrawn away.
            if (match.Tournament?.BracketPublishedAt is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Publish the bracket before entering results." };

            if (match.Tournament.Status == TournamentStatus.Finished)
                return new MatchResponseDTO { IsSuccess = false, Message = "This tournament is finished, so results are locked. Move it back to Running to correct one." };


            if (match.TeamAId is null || match.TeamBId is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Both teams must be known before a result can be entered." };

            if (match.Status is MatchStatus.Done or MatchStatus.Forfeit)
                return new MatchResponseDTO { IsSuccess = false, Message = "This match already has a result. Revert it first." };

            // An open match cannot have a played downstream match: the
            // team only moves on once this series is decided, so the
            // bracket-wide lock walk is skipped for AwaitingResult —
            // it loaded all ~1,022 matches on every map entry.
            var lockMessage = match.Status == MatchStatus.AwaitingResult
                ? null
                : await LockMessageAsync(match);
            if (lockMessage is not null)
                return new MatchResponseDTO { IsSuccess = false, Message = lockMessage };

            if (mapNumber < 1 || mapNumber > match.BestOf)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = $"This match is a best of {match.BestOf}, so it has maps 1 to {match.BestOf}."
                };

            var map = match.Maps.FirstOrDefault(m => m.MapNumber == mapNumber);
            if (map is null)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "That map is not in this match yet. Finish the veto first."
                };

            if (map.TeamAScore is not null)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = $"Map {mapNumber} already has a result."
                };

            // Maps are played in order. Entering map 3 first would let a series end
            // 2-0 on maps 1 and 3, with a decider that was never needed on record.
            var missingEarlier = match.Maps
                .Where(m => m.MapNumber < mapNumber && m.TeamAScore is null)
                .OrderBy(m => m.MapNumber)
                .FirstOrDefault();
            if (missingEarlier is not null)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = $"Map {missingEarlier.MapNumber} has no result yet. Enter the maps in order."
                };

            int a = enterMapResultDTO.TeamAScore;
            int b = enterMapResultDTO.TeamBScore;

            if (a < 0 || b < 0)
                return new MatchResponseDTO { IsSuccess = false, Message = "A score cannot be negative." };

            int high = Math.Max(a, b);
            int low = Math.Min(a, b);

            // A map ends 13 with the loser on 11 or less, or in overtime where the
            // winner leads by exactly two past 12-12. 14-11 never happened: the map
            // would already have ended at 13-11.
            bool realScore = (high == 13 && low <= 11)
                || (high > 13 && low >= 12 && high - low == 2);
            if (!realScore)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "A map ends at 13 with a two round lead, or in overtime (13-11, 14-12, 15-13...)."
                };

            if (high > MaxMapScore)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = $"A map score above {MaxMapScore} is not a real score. Check the digits."
                };

            // The score, the series row, the result log and the two placements are one change. Each
            // was its own save, so a failure in the middle left a match marked Done with the winner
            // never placed in the next round. (Transaction opened above,
            // with the bracket lock.)

            map.TeamAScore = a;
            map.TeamBScore = b;
            map.WinnerTeamId = a > b ? match.TeamAId : match.TeamBId;
            map.ResultEnteredByAdminId = adminUserId;
            map.ResultEnteredAt = DateTime.UtcNow;

            // The match row is written with every map, not only the deciding one. Two admins entering
            // two maps of the same series at the same moment then both touch this row, and the second
            // one fails with a conflict instead of leaving the series 2-0 with nobody having won it.
            _context.Entry(match).Property(m => m.Status).IsModified = true;

            await _context.SaveChangesAsync();

            // The series decides itself: the match is over the moment one side reaches the
            // maps it needs. Until then it stays open for the next map.
            int needed = match.BestOf / 2 + 1;
            int mapsA = match.Maps.Count(m => m.WinnerTeamId is not null && m.WinnerTeamId == match.TeamAId);
            int mapsB = match.Maps.Count(m => m.WinnerTeamId is not null && m.WinnerTeamId == match.TeamBId);

            if (mapsA < needed && mapsB < needed)
            {
                await transaction.CommitAsync();
                return await GetByIdAsync(matchId, true);
            }

            int winnerId = mapsA >= needed ? match.TeamAId.Value : match.TeamBId.Value;
            int loserId = mapsA >= needed ? match.TeamBId.Value : match.TeamAId.Value;

            match.WinnerTeamId = winnerId;
            match.ScoreEnteredByAdminId = adminUserId;
            match.Status = MatchStatus.Done;
            match.ConfirmedAt = DateTime.UtcNow;

            _context.MatchResultLogs.Add(new MatchResultLog
            {
                MatchId = match.Id,
                EnteredByAdminId = adminUserId,
                TeamAScore = mapsA,
                TeamBScore = mapsB,
                WinnerTeamId = winnerId,
                ScreenshotUrl = await LatestRoomScreenshotAsync(match.Id),
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            // A team that cannot be placed must not vanish behind a 200 OK:
            // refusing rolls the whole result back, so the admin sees the
            // conflict and the bracket stays as it was.
            if (match.NextMatchId is not null
                && !await BracketResolver.PlaceTeamAsync(_context, match.NextMatchId.Value, winnerId))
                throw new ConflictException(
                    "The winner could not be placed in the next match — it is full or already over. " +
                    "Nothing was saved; reload the bracket and check that match first.");

            if (match.LoserNextMatchId is not null
                && !await BracketResolver.PlaceTeamAsync(_context, match.LoserNextMatchId.Value, loserId))
                throw new ConflictException(
                    "The loser could not be placed in the lower bracket — that match is full or already over. " +
                    "Nothing was saved; reload the bracket and check that match first.");

            await _context.SaveChangesAsync();
            await BracketResolver.ResolveAsync(_context, match.TournamentId, adminUserId);
            await SyncTournamentStatusAsync(match.TournamentId);

            await transaction.CommitAsync();

            return await WithAffectedAsync(match);
        }

        public async Task<MatchResponseDTO> ForfeitAsync(int matchId, ForfeitMatchDTO forfeitMatchDTO, string adminUserId)
        {
            // Bracket lock from the first read, as in EnterMapResultAsync.
            var tournamentId = await _context.Matches.AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => (int?)m.TournamentId)
                .FirstOrDefaultAsync();
            if (tournamentId is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            await using var transaction = await _context.Database.BeginTransactionAsync();
            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, tournamentId.Value);
            if (!bracketLock.Acquired)
                return new MatchResponseDTO { IsSuccess = false, Message = "Another result is being entered right now, please try again in a moment." };
            _context.ChangeTracker.Clear();

            var match = await _context.Matches
                .Include(m => m.Round)
                .Include(m => m.Maps)
                .Include(m => m.Tournament)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            if (match.Status == MatchStatus.Bye)
                return new MatchResponseDTO { IsSuccess = false, Message = "This match is a bye, there is nothing to forfeit." };

            // Results only exist once the draw is announced. Before that the
            // bracket is still the admin's draft and can be redrawn away.
            if (match.Tournament?.BracketPublishedAt is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Publish the bracket before entering results." };

            if (match.Tournament.Status == TournamentStatus.Finished)
                return new MatchResponseDTO { IsSuccess = false, Message = "This tournament is finished, so results are locked. Move it back to Running to correct one." };


            if (match.TeamAId is null || match.TeamBId is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Both teams must be known before a forfeit can be given." };

            if (match.Status is MatchStatus.Done or MatchStatus.Forfeit)
                return new MatchResponseDTO { IsSuccess = false, Message = "This match already has a result. Revert it first." };

            // An open match cannot have a played downstream match: the
            // team only moves on once this series is decided, so the
            // bracket-wide lock walk is skipped for AwaitingResult —
            // it loaded all ~1,022 matches on every map entry.
            var lockMessage = match.Status == MatchStatus.AwaitingResult
                ? null
                : await LockMessageAsync(match);
            if (lockMessage is not null)
                return new MatchResponseDTO { IsSuccess = false, Message = lockMessage };

            int winnerId = forfeitMatchDTO.WinnerTeamId;

            if (winnerId != match.TeamAId && winnerId != match.TeamBId)
                return new MatchResponseDTO { IsSuccess = false, Message = "The winner has to be one of the two teams in this match." };

            int loserId = winnerId == match.TeamAId ? match.TeamBId.Value : match.TeamAId.Value;
            int needed = match.BestOf / 2 + 1;

            match.Status = MatchStatus.Forfeit;
            match.WinnerTeamId = winnerId;
            match.ConfirmedAt = DateTime.UtcNow;
            match.ScoreEnteredByAdminId = adminUserId;

            _context.MatchResultLogs.Add(new MatchResultLog
            {
                MatchId = match.Id,
                EnteredByAdminId = adminUserId,
                TeamAScore = winnerId == match.TeamAId ? needed : 0,
                TeamBScore = winnerId == match.TeamBId ? needed : 0,
                WinnerTeamId = winnerId,
                ScreenshotUrl = await LatestRoomScreenshotAsync(match.Id),
                CreatedAt = DateTime.UtcNow
            });

            // The match row saves first, alone: its X lock (held to
            // commit) is what serialises against a veto Start, which
            // UPDLOCKs Matches before touching VetoSessions. Reading
            // the open veto before this save inverted that order —
            // the forfeit could snapshot "no veto", wait on Start's
            // UPDLOCK at save time, then commit over the session
            // Start had just inserted, leaving it InProgress on a
            // forfeited match (or deadlock against Start's own
            // VetoSessions read when the cancel updated first).
            // After this save, Start either already committed (the
            // re-read below sees its session and cancels it) or is
            // waiting on the UPDLOCK and will re-read a forfeited
            // match and refuse. Same transaction throughout, so
            // nothing here is visible half-done.
            await _context.SaveChangesAsync();

            // A forfeit is recorded as a clean sweep. Maps entered before it would
            // still show in the match detail and inflate map difference, so the
            // partial series is cleared and the log is the only score left.
            foreach (var playedMap in match.Maps)
            {
                playedMap.TeamAScore = null;
                playedMap.TeamBScore = null;
                playedMap.WinnerTeamId = null;
                playedMap.ResultEnteredByAdminId = null;
                playedMap.ResultEnteredAt = null;
            }

            // A veto still running on this match is over with it: left open,
            // the captains could keep acting on a decided match.
            var openVeto = await _context.VetoSessions
                .FirstOrDefaultAsync(s => s.MatchId == match.Id && s.State == VetoState.InProgress);
            if (openVeto is not null)
                openVeto.State = VetoState.Cancelled;

            await _context.SaveChangesAsync();

            // A team that cannot be placed must not vanish behind a 200 OK:
            // refusing rolls the whole result back, so the admin sees the
            // conflict and the bracket stays as it was.
            if (match.NextMatchId is not null
                && !await BracketResolver.PlaceTeamAsync(_context, match.NextMatchId.Value, winnerId))
                throw new ConflictException(
                    "The winner could not be placed in the next match — it is full or already over. " +
                    "Nothing was saved; reload the bracket and check that match first.");

            if (match.LoserNextMatchId is not null
                && !await BracketResolver.PlaceTeamAsync(_context, match.LoserNextMatchId.Value, loserId))
                throw new ConflictException(
                    "The loser could not be placed in the lower bracket — that match is full or already over. " +
                    "Nothing was saved; reload the bracket and check that match first.");

            await _context.SaveChangesAsync();
            await BracketResolver.ResolveAsync(_context, match.TournamentId, adminUserId);
            await SyncTournamentStatusAsync(match.TournamentId);

            await transaction.CommitAsync();

            return await WithAffectedAsync(match);
        }

        public async Task<MatchResponseDTO> RevertResultAsync(int matchId, RevertMatchDTO revertMatchDTO, string adminUserId)
        {
            // The transaction starts before anything is read. The match and
            // the withdrawn set used to be loaded first, so a withdrawal
            // landing between those reads and the transaction slipped past
            // the guards below and the revert committed over it. Serializable
            // from the first read closes that window; clearing the tracker
            // first means an entity an earlier step in this request loaded
            // cannot hand back pre-transaction state.
            var tournamentId = await _context.Matches.AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => (int?)m.TournamentId)
                .FirstOrDefaultAsync();
            if (tournamentId is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            // Bracket lock before the chat locks below (fixed order:
            // bracket -> match-chat), serialising against a decisive
            // result landing downstream while this unwinds.
            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, tournamentId.Value);
            if (!bracketLock.Acquired)
                return new MatchResponseDTO { IsSuccess = false, Message = "Another result is being entered right now, please try again in a moment." };
            _context.ChangeTracker.Clear();

            var match = await _context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            if (match.Status is not (MatchStatus.Done or MatchStatus.Forfeit))
                return new MatchResponseDTO { IsSuccess = false, Message = "Only a confirmed result can be reverted." };

            // Both teams withdrew, so nobody won and nothing was placed downstream.
            // Reverting it would only hand the match back to two withdrawn teams for
            // the resolver to forfeit again on the next pass.
            if (match.WinnerTeamId is null)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "Both teams withdrew from this match, so there is no result to revert."
                };

            var withdrawnIds = await WithdrawnTeamIdsAsync(match.TournamentId);
            // No decided match with a withdrawn team on either side can be
            // reverted directly, matching MatchMapper.CanRevert. Reopening
            // a played result hands it to the resolver, which forfeits it
            // on the spot and destroys the entered scores. Reopening a
            // withdrawal forfeit just forfeits it straight back. And when
            // a manual forfeit's winner has since withdrawn, reopening
            // flips the win to the team that never showed up. Correcting
            // an earlier result still works: that pulls the survivor back
            // out of this match and the bracket recomputes.
            if ((match.TeamAId is not null && withdrawnIds.Contains(match.TeamAId.Value))
                || (match.TeamBId is not null && withdrawnIds.Contains(match.TeamBId.Value)))
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = match.Status == MatchStatus.Done
                        ? "A team in this match has withdrawn, so its played result can no longer be reverted."
                        : "A team in this match has withdrawn, so this forfeit stands. " +
                          "Revert an earlier result instead if the wrong team advanced."
                };

            // The lock check, the downstream veto cleanup and the unwind
            // itself are inside the same transaction, so a veto started
            // (or a result entered) downstream cannot survive a revert
            // that commits over it. Serializable, because under READ
            // COMMITTED a downstream map result entered between the lock
            // check and the cleanup was read by the cleanup and deleted
            // with the veto.

            var lockMessage = await LockMessageAsync(match);
            if (lockMessage is not null)
                return new MatchResponseDTO { IsSuccess = false, Message = lockMessage };

            // The team is about to be taken back out of the next match, so anything that match
            // already holds from it has to go too: its veto was played by a team that will not be
            // there, and its map rows name a side picker who is gone. That reaches past the next
            // match when the team walked through a bye, so every downstream match is cleaned.
            // Entered map results downstream already refused the revert above, in the lock
            // check, so what is cleaned here is only vetoes that were never played out.
            var siblings = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == match.TournamentId)
                .ToListAsync();

            var downstreamIds = BracketResolver.DownstreamIds(siblings, match).ToList();

            // Chat locks before the cleanup snapshots screenshot ids, held
            // to commit (see MatchChatLockScope): a send into a downstream
            // room either lands first and its screenshot is deleted with
            // the room, or waits and then refuses on the missing room.
            await using var chatLocks = await MatchChatLockScope
                .BeginAsync(_context, downstreamIds, timeoutMs: 30000);
            if (!chatLocks.Acquired)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "A match chat is busy right now, please try again in a moment."
                };

            var winnerId = match.WinnerTeamId;
            var loserId = winnerId == match.TeamAId ? match.TeamBId : match.TeamAId;

            // If a downstream match was played while this revert was being prepared,
            // the team cannot be pulled out of it. Rolling back and saying so beats
            // committing a bracket where the reverted team is still standing in a
            // match it no longer belongs in.
            if (match.NextMatchId is not null && winnerId is not null
                && !await BracketResolver.RemoveTeamAsync(_context, match.NextMatchId.Value, winnerId.Value))
                throw new ConflictException(
                    "A later match was played while this revert was being prepared, so it was not applied. Reload and try again.");

            if (match.LoserNextMatchId is not null && loserId is not null
                && !await BracketResolver.RemoveTeamAsync(_context, match.LoserNextMatchId.Value, loserId.Value))
                throw new ConflictException(
                    "A later match was played while this revert was being prepared, so it was not applied. Reload and try again.");

            match.WinnerTeamId = null;
            match.ConfirmedAt = null;
            match.ScoreEnteredByAdminId = null;
            match.Status = match.TeamAId is not null && match.TeamBId is not null
                ? MatchStatus.AwaitingResult
                : MatchStatus.Scheduled;

            // Append-only: a revert is recorded as an entry with no winner.
            _context.MatchResultLogs.Add(new MatchResultLog
            {
                MatchId = match.Id,
                EnteredByAdminId = adminUserId,
                TeamAScore = 0,
                TeamBScore = 0,
                WinnerTeamId = null,
                ScreenshotUrl = null,
                Note = string.IsNullOrWhiteSpace(revertMatchDTO.Reason)
                    ? null
                    : revertMatchDTO.Reason.Trim()[..Math.Min(300, revertMatchDTO.Reason.Trim().Length)],
                CreatedAt = DateTime.UtcNow
            });

            // The match rows save before any downstream veto is
            // touched, in the lock order a veto Start takes
            // (Matches UPDLOCK, then VetoSessions). Deleting the
            // downstream sessions first inverted it: this
            // transaction held serializable locks on VetoSessions
            // while waiting for the X lock on a match Start had
            // UPDLOCKed, and Start waited on the session rows —
            // AB-BA — or Start committed a fresh session after the
            // cleanup snapshot and the revert committed over it,
            // leaving a veto for a pairing that no longer exists.
            // Touching every downstream row (not only the ones
            // RemoveTeamAsync changed) puts the X lock on each
            // match whose session is about to be deleted: a Start
            // already in flight finishes first and its session is
            // in the cleanup below; a Start arriving after waits
            // on the UPDLOCK and then re-reads the pulled-out
            // teams and refuses. Same transaction throughout.
            if (downstreamIds.Count > 0)
            {
                var downstream = await _context.Matches
                    .Where(m => downstreamIds.Contains(m.Id))
                    .ToListAsync();
                foreach (var downstreamMatch in downstream)
                    _context.Entry(downstreamMatch)
                        .Property(m => m.Status).IsModified = true;
            }

            await _context.SaveChangesAsync();

            var orphanedScreenshots = downstreamIds.Count > 0
                ? await ClearDownstreamVetoAsync(downstreamIds)
                : new List<string>();

            // Clearing the maps, pulling both teams out of the next matches, the log entry and the
            // bracket recompute are one change. Half of it would leave the bracket lying.
            foreach (var playedMap in await _context.MatchMaps.Where(m => m.MatchId == match.Id).ToListAsync())
            {
                playedMap.TeamAScore = null;
                playedMap.TeamBScore = null;
                playedMap.WinnerTeamId = null;
                playedMap.ResultEnteredByAdminId = null;
                playedMap.ResultEnteredAt = null;
            }

            await _context.SaveChangesAsync();
            // Taking a team back out can leave a bye behind, so the bracket is recomputed.
            await BracketResolver.ResolveAsync(_context, match.TournamentId, adminUserId);
            await SyncTournamentStatusAsync(match.TournamentId);

            await transaction.CommitAsync();

            // After the commit, so a rolled-back revert keeps its
            // screenshots. Legacy messages carry no public id; those
            // assets leak (OPS.md).
            await MatchChatAssets.DeleteQuietlyAsync(
                _files, _logger, orphanedScreenshots);

            // The downstream closure was already walked for the veto
            // cleanup; those rooms (vetoes cleared, teams pulled out)
            // are exactly the ones that must refetch.
            var response = await GetByIdAsync(matchId, true);
            response.AffectedMatchIds = downstreamIds.Prepend(matchId).ToList();
            return response;
        }

        // The match plus its whole downstream winner/loser closure:
        // a deciding result places the winner and loser into the
        // next matches, and ResolveAsync may walk them further
        // through byes or withdrawal forfeits, cancelling vetoes on
        // the way. One projection of ids/links, like LockMessageAsync.
        private async Task<MatchResponseDTO> WithAffectedAsync(Match match)
        {
            var response = await GetByIdAsync(match.Id, true);
            if (match.NextMatchId is null && match.LoserNextMatchId is null)
            {
                response.AffectedMatchIds = new List<int> { match.Id };
                return response;
            }

            var links = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == match.TournamentId)
                .Select(m => new { m.Id, m.NextMatchId, m.LoserNextMatchId })
                .ToListAsync();
            var stubs = links.Select(l => new Match
            {
                Id = l.Id,
                NextMatchId = l.NextMatchId,
                LoserNextMatchId = l.LoserNextMatchId,
            }).ToList();
            response.AffectedMatchIds = BracketResolver
                .DownstreamIds(stubs, match)
                .Prepend(match.Id)
                .ToList();
            return response;
        }

        // The mid-series correction: an admin who mistypes map 1 of a BO3 used
        // to have no way back — entering again is refused, revert only takes a
        // decided series, and the veto reset refuses while a score exists — so
        // the only escape was fake scores to close the series, then revert,
        // polluting the log. Only the latest entered map can come off, and only
        // while the series is open, so this cannot rewrite a decided match or
        // pull a map out from under later ones.
        public async Task<MatchResponseDTO> RemoveLastMapResultAsync(int matchId, int mapNumber, string adminUserId)
        {
            var match = await _context.Matches
                .Include(m => m.Maps)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            if (match.Status != MatchStatus.AwaitingResult)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "Only a map in an open series can be removed. Revert a decided result instead."
                };

            var entered = match.Maps
                .Where(m => m.TeamAScore is not null)
                .OrderBy(m => m.MapNumber)
                .ToList();
            var last = entered.LastOrDefault();

            if (last is null || last.MapNumber != mapNumber)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = last is null
                        ? "No map result has been entered yet."
                        : $"Only the latest entered map (map {last.MapNumber}) can be removed."
                };

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var removed = $"{last.TeamAScore}-{last.TeamBScore}";
            last.TeamAScore = null;
            last.TeamBScore = null;
            last.WinnerTeamId = null;
            last.ResultEnteredByAdminId = null;
            last.ResultEnteredAt = null;

            // Same row touch as entering a result, so a concurrent entry and
            // removal conflict instead of interleaving.
            _context.Entry(match).Property(m => m.Status).IsModified = true;

            var mapsA = match.Maps.Count(m => m.WinnerTeamId is not null && m.WinnerTeamId == match.TeamAId);
            var mapsB = match.Maps.Count(m => m.WinnerTeamId is not null && m.WinnerTeamId == match.TeamBId);
            _context.MatchResultLogs.Add(new MatchResultLog
            {
                MatchId = match.Id,
                EnteredByAdminId = adminUserId,
                TeamAScore = mapsA,
                TeamBScore = mapsB,
                WinnerTeamId = null,
                Note = $"Map {mapNumber} result removed (was {removed}).",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation(
                "Admin {AdminId} removed the map {MapNumber} result ({Removed}) from match {MatchId}.",
                adminUserId, mapNumber, removed, matchId);

            return await GetByIdAsync(matchId, true);
        }

        public async Task<MatchResultLogListResponseDTO> GetResultLogAsync(int matchId)
        {
            var exists = await _context.Matches.AnyAsync(m => m.Id == matchId);
            if (!exists)
                return new MatchResultLogListResponseDTO { IsSuccess = false, Message = "Match not found." };

            var logs = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.MatchId == matchId)
                .OrderByDescending(l => l.CreatedAt)
                .ThenByDescending(l => l.Id)
                .Select(l => new MatchResultLogDTO
                {
                    Id = l.Id,
                    TeamAScore = l.TeamAScore,
                    TeamBScore = l.TeamBScore,
                    WinnerTeamId = l.WinnerTeamId,
                    ScreenshotUrl = l.ScreenshotUrl,
                    EnteredByAdminId = l.EnteredByAdminId,
                    Note = l.Note,
                    CreatedAt = l.CreatedAt
                })
                .ToListAsync();

            return new MatchResultLogListResponseDTO { IsSuccess = true, Message = "History loaded.", Logs = logs };
        }

        // Reverting a result used to leave the downstream match's veto and map rows behind, so the
        // team that replaced the reverted one walked into a veto it never played. This is the same
        // cleanup an admin would do by hand with "reset veto", done where the problem is created.
        // Returns the Cloudinary ids of the screenshots whose rows were
        // deleted, for the caller to delete after commit.
        private async Task<List<string>> ClearDownstreamVetoAsync(List<int> matchIds)
        {
            var sessions = await _context.VetoSessions
                .Include(s => s.Steps)
                .Where(s => matchIds.Contains(s.MatchId))
                .ToListAsync();

            if (sessions.Count > 0)
            {
                _context.VetoSteps.RemoveRange(sessions.SelectMany(s => s.Steps));
                _context.VetoSessions.RemoveRange(sessions);
            }

            var maps = await _context.MatchMaps
                .Where(m => matchIds.Contains(m.MatchId))
                .ToListAsync();

            if (maps.Count > 0)
                _context.MatchMaps.RemoveRange(maps);

            // The room belongs to the pairing, not the match slot: leaving
            // it would show the incoming captain the old teams' conversation
            // (lobby codes included) and could attach their screenshot to
            // the new series' result log.
            var rooms = await _context.MatchRooms
                .Where(r => matchIds.Contains(r.MatchId))
                .ToListAsync();

            if (rooms.Count == 0)
                return new List<string>();

            var roomIds = rooms.Select(r => r.Id).ToList();
            // Ids only, not the messages themselves: a full room is 500
            // rows whose bodies nobody here reads.
            var screenshotIds = await _context.MatchMessages
                .AsNoTracking()
                .Where(m => roomIds.Contains(m.MatchRoomId) && m.ImagePublicId != null)
                .Select(m => m.ImagePublicId!)
                .ToListAsync();

            // Messages cascade from the room.
            _context.MatchRooms.RemoveRange(rooms);
            return screenshotIds;
        }

        // Locked once a match fed by this one has been played: no silent cascade. The
        // check walks every downstream match, through byes. The message names the way
        // out, because the two lock reasons unwind differently: a played match can be
        // reverted, but a series with a map entered and no result yet cannot — telling
        // the admin to revert it sends them in a circle.
        private async Task<string?> LockMessageAsync(Match match)
        {
            if (match.NextMatchId is null && match.LoserNextMatchId is null) return null;

            // Projection of ids/links/status, not every match with its
            // maps: on a 300-team bracket this is 1,022 rows either way,
            // but only the columns the walk reads.
            var links = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == match.TournamentId)
                .Select(m => new
                {
                    m.Id,
                    m.Status,
                    m.TeamAId,
                    m.TeamBId,
                    m.WinnerTeamId,
                    m.NextMatchId,
                    m.LoserNextMatchId,
                    HasEnteredMap = m.Maps.Any(map => map.TeamAScore != null)
                })
                .ToListAsync();

            var stubs = links.Select(l => new Match
            {
                Id = l.Id,
                Status = l.Status,
                TeamAId = l.TeamAId,
                TeamBId = l.TeamBId,
                WinnerTeamId = l.WinnerTeamId,
                NextMatchId = l.NextMatchId,
                LoserNextMatchId = l.LoserNextMatchId,
            }).ToList();
            var enteredById = links.ToDictionary(l => l.Id, l => l.HasEnteredMap);

            var downstream = BracketResolver.DownstreamIds(stubs, match);
            var later = stubs.Where(m => downstream.Contains(m.Id)).ToList();

            var withdrawn = await WithdrawnTeamIdsAsync(match.TournamentId);
            if (later.Any(m => m.Status == MatchStatus.Done
                               || (m.Status == MatchStatus.Forfeit && m.WinnerTeamId is not null
                                   && !BracketResolver.IsWithdrawalForfeit(m, withdrawn))))
                return "A later match has already been played. Revert that result first.";

            if (later.Any(m => enteredById[m.Id]))
                return "A map result is already entered in a later match, but that series is not finished yet. Finish that series and revert it first.";

            return null;
        }

        private async Task<HashSet<int>> WithdrawnTeamIdsAsync(int tournamentId) =>
            (await _context.Teams
                .AsNoTracking()
                .Where(t => t.TournamentId == tournamentId && t.Status == TeamStatus.Withdrawn)
                .Select(t => t.Id)
                .ToListAsync()).ToHashSet();

        private async Task SyncTournamentStatusAsync(int tournamentId)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);
            if (tournament is null) return;

            if (await BracketResolver.AllMatchesFinishedAsync(_context, tournamentId))
            {
                if (tournament.Status != TournamentStatus.Finished)
                {
                    tournament.Status = TournamentStatus.Finished;
                    await _context.SaveChangesAsync();
                }
                return;
            }

            // Reverting a result after the last match closed the tournament has to bring it back,
            // otherwise it stays Finished with the bracket open again.
            if (tournament.Status is TournamentStatus.Registration or TournamentStatus.Finished)
            {
                tournament.Status = TournamentStatus.Running;
                await _context.SaveChangesAsync();
            }
        }

        // The captain posts the result screenshot into the match room. The append-only result trail
        // keeps a pointer to the last one, so the proof of a series stays findable from the log.
        private async Task<string?> LatestRoomScreenshotAsync(int matchId)
        {
            return await _context.MatchMessages
                .Where(m => m.MatchRoom.MatchId == matchId && m.MatchRoom.TeamId == null && m.ImageUrl != null)
                .OrderByDescending(m => m.SentAt)
                .Select(m => m.ImageUrl)
                .FirstOrDefaultAsync();
        }
    }
}