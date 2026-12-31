using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ValorantTournament.Application.DTOs.VetoDTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class VetoService : IVetoService
    {
        private const int RequiredActiveMaps = 7;

        private readonly AppDbContext _context;

        public VetoService(AppDbContext context)
        {
            _context = context;
        }

        // The match plus the two tournament facts and the round time
        // the veto checks read, projected in one query. This used to
        // Include(Round).Include(Tournament), dragging the whole
        // tournament row (Rules text included) into every veto read,
        // start and act to answer "published yet, finished yet, opens
        // when". The navigations stay unloaded; nothing downstream
        // reads them (BuildDTOAsync/CanViewAsync use ids and BestOf).
        private sealed record LoadedMatch(
            Match Match, TournamentStatus TournamentStatus,
            DateTime? BracketPublishedAt, DateTime? RoundScheduledAt)
        {
            public string? BlockedReason() => MatchSchedule.BlockedReason(
                Match.Status, Match.ScheduledAt ?? RoundScheduledAt,
                BracketPublishedAt, DateTime.UtcNow);
        }

        private async Task<LoadedMatch?> LoadMatchAsync(int matchId, bool tracking)
        {
            var query = _context.Matches.Where(m => m.Id == matchId);
            if (!tracking)
                query = query.AsNoTracking();
            var row = await query
                .Select(m => new
                {
                    Match = m,
                    TournamentStatus = m.Tournament.Status,
                    m.Tournament.BracketPublishedAt,
                    RoundScheduledAt = m.Round.ScheduledAt
                })
                .FirstOrDefaultAsync();
            return row is null
                ? null
                : new LoadedMatch(row.Match, row.TournamentStatus,
                    row.BracketPublishedAt, row.RoundScheduledAt);
        }

        public async Task<VetoResponseDTO> GetAsync(int matchId, string userId, bool isAdmin)
        {
            var loaded = await LoadMatchAsync(matchId, tracking: false);
            var match = loaded?.Match;

            // Permission before existence: a stranger probing match ids got
            // 404 for "no such match / veto not started" and 403 for a live
            // veto, which maps out which matches exist and where their veto
            // stands. Captains and admins still get the 404s below (the
            // client shows "start the veto" off the not-started one).
            if (match is null)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = isAdmin
                        ? "Match not found."
                        : "Only the two captains and the admin can open the veto."
                };

            if (!await CanViewAsync(match, userId, isAdmin))
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the two captains and the admin can open the veto." };

            // Same unpublished-draft gate as Start, checked before the
            // session lookup: a captain must not learn (or open) a veto
            // left on a bracket that was drawn but never published. The
            // answer is the permission one, not "publish first": the
            // captain passed CanViewAsync precisely because the draft
            // pairs their team in this match, so a distinct message
            // would let them scan match ids and map the unpublished
            // pairing before the draw is announced.
            if (!isAdmin && loaded!.BracketPublishedAt is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the two captains and the admin can open the veto." };

            if (!isAdmin)
            {
                var blocked = loaded!.BlockedReason();
                if (blocked is not null)
                    return new VetoResponseDTO { IsSuccess = false, Message = blocked };
            }

            var session = await _context.VetoSessions
                .AsNoTracking()
                .Include(s => s.Steps)
                .FirstOrDefaultAsync(s => s.MatchId == matchId);

            if (session is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "The veto has not started yet." };

            return new VetoResponseDTO
            {
                IsSuccess = true,
                Message = "Veto loaded.",
                Veto = await BuildDTOAsync(session, match)
            };
        }

        public async Task<VetoResponseDTO> StartAsync(int matchId, string userId, bool isAdmin)
        {
            var loaded = await LoadMatchAsync(matchId, tracking: true);
            var match = loaded?.Match;

            // Permission before existence, same as GetAsync: the state checks
            // below (unpublished, finished, locked, teams unknown, over) each
            // answered a stranger differently, so probing match ids through
            // Start mapped the bracket just as well as through Get.
            if (match is null)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = isAdmin
                        ? "Match not found."
                        : "Only the two captains and the admin can start the veto."
                };

            if (!await CanViewAsync(match, userId, isAdmin))
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the two captains and the admin can start the veto." };

            // Same rule as entering results: no play before the draw is announced.
            // A veto started on the draft would also block redrawing it.
            // Non-admins get the permission answer (see GetAsync): a
            // captain who can view this match only because the draft
            // pairs them here must not be able to tell that from a
            // match they have no part in.
            if (loaded!.BracketPublishedAt is null)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = isAdmin
                        ? "Publish the bracket before starting the veto."
                        : "Only the two captains and the admin can start the veto."
                };

            if (loaded!.TournamentStatus == TournamentStatus.Finished)
                return new VetoResponseDTO { IsSuccess = false, Message = "This tournament is finished." };

            if (!isAdmin)
            {
                var blocked = loaded!.BlockedReason();
                if (blocked is not null)
                    return new VetoResponseDTO { IsSuccess = false, Message = blocked };
            }

            if (match.TeamAId is null || match.TeamBId is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "Both teams must be known before the veto can start." };

            if (match.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit)
                return new VetoResponseDTO { IsSuccess = false, Message = "This match is already over." };

            // Shared map-pool lock from here (see MapPoolLockScope):
            // counting the active pool and creating the session must not
            // race an admin toggling a map, but starts for different
            // matches must run in parallel. Serializable deadlocked
            // them against each other on the missing VetoSessions row.
            await using var poolLock = await MapPoolLockScope.BeginAsync(_context, exclusive: false);
            if (!poolLock.Acquired)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = "The map pool is being changed right now. Try again in a moment."
                };

            // Lock the match row itself (UPDLOCK, held to commit) before
            // the re-read below. The pool lock alone did not stop a
            // forfeit/withdraw/result landing between the re-read and
            // the session insert: those paths never take the pool lock,
            // so the re-read saw a live match, the forfeit committed,
            // and the insert still left an InProgress session on a
            // finished match. With the row locked, a racing writer of
            // the match either committed before this lock (the re-read
            // sees it and refuses) or waits until the session exists
            // (and then forfeits a match whose veto it can see). Two
            // captains starting the same match also serialise here:
            // the second waits, then finds the winner's session below
            // instead of racing it to the unique index. SQL Server
            // only; the SQLite suite has no row locks to take.
            await LockMatchRowAsync(matchId);

            // Re-read the match inside the lock. The checks above ran on
            // a copy loaded before it, and a forfeit/withdraw landing in
            // between used to leave an InProgress session on a finished
            // match: Act and Reset both refuse a forfeit, so nobody
            // could finish or clear it and the pool froze site-wide.
            var fresh = await _context.Matches
                .AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => new
                {
                    m.Status,
                    m.TeamAId,
                    m.TeamBId,
                    m.BestOf,
                    TournamentStatus = m.Tournament.Status,
                    m.Tournament.BracketPublishedAt
                })
                .FirstOrDefaultAsync();

            if (fresh is null)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = isAdmin
                        ? "Match not found."
                        : "Only the two captains and the admin can start the veto."
                };

            if (fresh.BracketPublishedAt is null)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = isAdmin
                        ? "Publish the bracket before starting the veto."
                        : "Only the two captains and the admin can start the veto."
                };

            if (fresh.TournamentStatus == TournamentStatus.Finished)
                return new VetoResponseDTO { IsSuccess = false, Message = "This tournament is finished." };

            if (fresh.TeamAId is null || fresh.TeamBId is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "Both teams must be known before the veto can start." };

            if (fresh.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit)
                return new VetoResponseDTO { IsSuccess = false, Message = "This match is already over." };

            // The teams may also have changed since the permission check
            // above; the caller must still captain one of them.
            if (!isAdmin
                && !await IsCaptainOfAsync(fresh.TeamAId.Value, userId)
                && !await IsCaptainOfAsync(fresh.TeamBId.Value, userId))
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the two captains and the admin can start the veto." };

            match.Status = fresh.Status;
            match.TeamAId = fresh.TeamAId;
            match.TeamBId = fresh.TeamBId;
            match.BestOf = fresh.BestOf;
            // Detach so the saves below never write the match row back
            // (the fresh values are for checks and the DTO only).
            _context.Entry(match).State = EntityState.Detached;

            var existing = await _context.VetoSessions
                .Include(s => s.Steps)
                .FirstOrDefaultAsync(s => s.MatchId == matchId);

            // A session left behind by a revert names teams that are no longer in
            // this match. Returning it as "already running" would stick the new
            // teams with a veto they cannot act in; it falls through and is
            // replaced below instead.
            // Stale if ANY step names a team no longer in the match, not
            // only the first picker: swapping the second team used to leave
            // a session the new captain had no step in.
            bool existingIsStale = existing is not null
                && existing.Steps.Any(s => s.TeamId != match.TeamAId && s.TeamId != match.TeamBId);

            if (existing is not null && !existingIsStale
                && existing.State is VetoState.InProgress or VetoState.Completed)
            {
                int runningId = existing.Id;
                await poolLock.CommitAsync();
                return await StartedResponseAsync(runningId, match, "The veto is already running.");
            }

            var activeMaps = await _context.Maps
                .AsNoTracking()
                .Where(m => m.IsActive)
                .OrderBy(m => m.Name)
                .ToListAsync();

            if (activeMaps.Count != RequiredActiveMaps)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = $"The veto needs exactly {RequiredActiveMaps} active maps, and there are {activeMaps.Count}."
                };

            if (match.BestOf is not (1 or 3 or 5))
                return new VetoResponseDTO { IsSuccess = false, Message = "The veto supports best of 1, 3 and 5 only." };

            if (existing is not null)
            {
                _context.VetoSteps.RemoveRange(existing.Steps);
                _context.VetoSessions.Remove(existing);
                // Map rows from the stale session name its side picker too.
                var staleMaps = await _context.MatchMaps
                    .Where(m => m.MatchId == matchId)
                    .ToListAsync();
                _context.MatchMaps.RemoveRange(staleMaps);
                await _context.SaveChangesAsync();
            }

            int firstPickTeamId = Random.Shared.Next(2) == 0 ? match.TeamAId.Value : match.TeamBId.Value;
            int otherTeamId = firstPickTeamId == match.TeamAId ? match.TeamBId.Value : match.TeamAId.Value;

            var session = new VetoSession
            {
                MatchId = matchId,
                FirstPickTeamId = firstPickTeamId,
                CurrentStepNumber = 1,
                State = VetoState.InProgress,
                StartedAt = DateTime.UtcNow
            };

            var order = OrderFor(match.BestOf);
            for (int i = 0; i < order.Count; i++)
            {
                session.Steps.Add(new VetoStep
                {
                    StepNumber = i + 1,
                    TeamId = order[i].IsFirstTeam ? firstPickTeamId : otherTeamId,
                    Action = order[i].Action
                });
            }

            _context.VetoSessions.Add(session);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                // Both captains started at once; the other session is the
                // veto. Hand it back instead of a misleading conflict.
                _context.ChangeTracker.Clear();
                var winnerId = await _context.VetoSessions
                    .AsNoTracking()
                    .Where(s => s.MatchId == matchId)
                    .Select(s => (int?)s.Id)
                    .FirstOrDefaultAsync();
                if (winnerId is not null)
                {
                    await poolLock.CommitAsync();
                    return await StartedResponseAsync(winnerId.Value, match, "The veto is already running.");
                }
                throw;
            }

            int createdId = session.Id;
            // Build the DTO after commit: its four queries used to hold
            // the transaction (and every lock it carried) open.
            await poolLock.CommitAsync();
            return await StartedResponseAsync(createdId, match, "The veto has started.");
        }

        private async Task<VetoResponseDTO> StartedResponseAsync(int sessionId, Match match, string message)
        {
            var session = await _context.VetoSessions
                .AsNoTracking()
                .Include(s => s.Steps)
                .FirstAsync(s => s.Id == sessionId);
            return new VetoResponseDTO
            {
                IsSuccess = true,
                Message = message,
                Veto = await BuildDTOAsync(session, match)
            };
        }

        public async Task<VetoResponseDTO> ActAsync(int matchId, int stepNumber, VetoActionDTO vetoActionDTO, string userId, bool isAdmin)
        {
            var loaded = await LoadMatchAsync(matchId, tracking: true);
            var match = loaded?.Match;

            // Permission before existence, same as GetAsync: a stranger used
            // to learn whether the session exists, which step it is on and
            // whether the teams changed, all before the captain check below.
            // The other captain still passes CanViewAsync and reaches the
            // step check, so their "belongs to the other team" is unchanged.
            if (match is null)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = isAdmin
                        ? "Match not found."
                        : "Only the two captains and the admin can act in this veto."
                };

            if (!await CanViewAsync(match, userId, isAdmin))
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the two captains and the admin can act in this veto." };

            // Unpublished draft: the permission answer, before the
            // finished/blocked state checks below (BlockedReason names
            // the unpublished bracket). A captain paired only in the
            // draft must not learn that by probing match ids — the
            // same oracle Get/Start close. Reset needs no gate: it
            // refuses every non-admin before touching the match.
            if (!isAdmin && loaded!.BracketPublishedAt is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the two captains and the admin can act in this veto." };

            if (loaded!.TournamentStatus == TournamentStatus.Finished)
                return new VetoResponseDTO { IsSuccess = false, Message = "This tournament is finished." };

            if (!isAdmin)
            {
                var blocked = loaded!.BlockedReason();
                if (blocked is not null)
                    return new VetoResponseDTO { IsSuccess = false, Message = blocked };
            }

            var session = await _context.VetoSessions
                .Include(s => s.Steps)
                .FirstOrDefaultAsync(s => s.MatchId == matchId);

            if (session is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "The veto has not started yet." };

            if (session.State != VetoState.InProgress)
                return new VetoResponseDTO { IsSuccess = false, Message = "The veto is not running." };

            if (session.CurrentStepNumber != stepNumber)
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = $"It is step {session.CurrentStepNumber} now, not step {stepNumber}."
                };

            var step = session.Steps.FirstOrDefault(s => s.StepNumber == stepNumber);
            if (step is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "Step not found." };

            // The veto was started by the teams that were in this match then. If a
            // revert has since taken one of them out, its steps must not act on a
            // match it no longer belongs in — starting the veto never touched the
            // match row, so nothing else would have caught the swap.
            if (match.TeamAId is null || match.TeamBId is null
                || session.Steps.Any(s => s.TeamId != match.TeamAId && s.TeamId != match.TeamBId))
                return new VetoResponseDTO
                {
                    IsSuccess = false,
                    Message = "The teams in this match changed since the veto started. Reset the veto and start it again."
                };

            if (match.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit)
                return new VetoResponseDTO { IsSuccess = false, Message = "This match is already over." };

            if (!isAdmin && !await IsCaptainOfAsync(step.TeamId, userId))
                return new VetoResponseDTO { IsSuccess = false, Message = "This step belongs to the other team." };

            if (step.Action == VetoAction.SidePick)
            {
                // By name only: Enum.TryParse happily turns "999" into a
                // MapSide that does not exist and would store it as the pick.
                var side = vetoActionDTO.Side?.Trim() switch
                {
                    var name when string.Equals(name, nameof(MapSide.Attack), StringComparison.OrdinalIgnoreCase)
                        => (MapSide?)MapSide.Attack,
                    var name when string.Equals(name, nameof(MapSide.Defense), StringComparison.OrdinalIgnoreCase)
                        => (MapSide?)MapSide.Defense,
                    _ => null
                };
                if (side is null)
                    return new VetoResponseDTO { IsSuccess = false, Message = "Choose a side: Attack or Defense." };

                step.Side = side.Value;
                step.ActedAt = DateTime.UtcNow;
                step.ActedByAdminId = isAdmin ? userId : null;
            }
            else
            {
                var map = await _context.Maps.AsNoTracking().FirstOrDefaultAsync(m => m.Id == vetoActionDTO.MapId);
                if (map is null)
                    return new VetoResponseDTO { IsSuccess = false, Message = "Map not found." };

                if (!map.IsActive)
                    return new VetoResponseDTO { IsSuccess = false, Message = "That map is not in the active pool." };

                if (session.Steps.Any(s => s.MapId == map.Id))
                    return new VetoResponseDTO { IsSuccess = false, Message = "That map has already been used in this veto." };

                step.MapId = map.Id;
                step.MapName = map.Name;
                step.ActedAt = DateTime.UtcNow;
                step.ActedByAdminId = isAdmin ? userId : null;
            }

            session.CurrentStepNumber = stepNumber + 1;

            bool finished = session.Steps.All(s => s.Action == VetoAction.SidePick ? s.Side is not null : s.MapId is not null);

            if (finished)
            {
                var usedMapIds = session.Steps.Where(s => s.MapId is not null).Select(s => s.MapId!.Value).ToHashSet();

                var unused = await _context.Maps
                    .AsNoTracking()
                    .Where(m => m.IsActive && !usedMapIds.Contains(m.Id))
                    .OrderBy(m => m.Name)
                    .ToListAsync();

                // The pool grew mid-veto: more than one map is left, so
                // there is no single decider to pick deterministically.
                if (unused.Count > 1 && !session.Steps.Any(s => s.IsDeciderSide))
                    return new VetoResponseDTO
                    {
                        IsSuccess = false,
                        Message = "The map pool changed during this veto and more than one map is left. " +
                                  "Set the pool back to exactly seven active maps, then repeat this step."
                    };

                var decider = unused.FirstOrDefault();

                if (decider is not null && !session.Steps.Any(s => s.IsDeciderSide))
                {
                    var deciderTeamId = session.FirstPickTeamId;

                    session.Steps.Add(new VetoStep
                    {
                        StepNumber = session.Steps.Count + 1,
                        TeamId = deciderTeamId,
                        Action = VetoAction.SidePick,
                        IsDeciderSide = true,
                        MapId = decider.Id,
                        MapName = decider.Name
                    });

                    session.CurrentStepNumber = session.Steps.Count;
                    finished = false;
                }
                else
                {
                    // The decider is the seventh map. If the pool shrank while the veto was running
                    // there is none left, and completing here would finish the series with fewer
                    // maps than the best of: a BO3 at 1-1 that can never be entered. Refused, and
                    // nothing is saved, so the step can simply be repeated once a map is back.
                    bool deciderChosen = session.Steps.Any(s => s.IsDeciderSide);
                    int pickedMaps = session.Steps.Count(s => s.Action == VetoAction.Pick && s.MapId is not null);
                    int seriesMaps = pickedMaps + (deciderChosen || decider is not null ? 1 : 0);

                    if (seriesMaps < match.BestOf)
                        return new VetoResponseDTO
                        {
                            IsSuccess = false,
                            Message = $"This is a best of {match.BestOf} and only {seriesMaps} maps are left in the pool. Activate another map, then repeat this step."
                        };

                    session.State = VetoState.Completed;
                    session.CompletedAt = DateTime.UtcNow;

                    await BuildMatchMapsAsync(match, session);
                }
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                // Two requests reached the last step at once and both tried to add the decider step,
                // so the second hits the unique index on (session, step number). Its work is not
                // needed: the first one already advanced the veto. Report where the veto stands now
                // instead of a 500 for an action that, from the caller's side, did happen.
                var current = await _context.VetoSessions
                    .AsNoTracking()
                    .Include(s => s.Steps)
                    .FirstOrDefaultAsync(s => s.MatchId == matchId);

                if (current is null)
                    return new VetoResponseDTO
                    {
                        IsSuccess = false,
                        Message = "The veto changed while this was saving. Reload the page."
                    };

                return new VetoResponseDTO
                {
                    IsSuccess = true,
                    Message = "The veto was already advanced. This is where it stands now.",
                    Veto = await BuildDTOAsync(current, match)
                };
            }
            // A concurrency clash or a real SQL failure is not "already
            // advanced": it propagates, and the middleware answers the
            // conflict (or 500 with a reference) it actually is.

            return new VetoResponseDTO
            {
                IsSuccess = true,
                Message = finished ? "The veto is done." : "Saved.",
                Veto = await BuildDTOAsync(session, match)
            };
        }

        public async Task<VetoResponseDTO> ResetAsync(int matchId, string userId, bool isAdmin)
        {
            if (!isAdmin)
                return new VetoResponseDTO { IsSuccess = false, Message = "Only the admin can reset the veto." };

            var match = await _context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "Match not found." };

            var session = await _context.VetoSessions
                .Include(s => s.Steps)
                .FirstOrDefaultAsync(s => s.MatchId == matchId);

            // An InProgress session on an over match is an orphan (the
            // match was forfeited/withdrawn around its start): Act
            // refuses it, and refusing reset too left it freezing the
            // map pool until someone edited SQL by hand. Cleaning that
            // up is exactly the admin's job here. A completed veto on
            // an over match is history and stays.
            bool orphaned = session is not null
                && session.State == VetoState.InProgress
                && match.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit;

            if (match.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit && !orphaned)
                return new VetoResponseDTO { IsSuccess = false, Message = "This match is already over." };

            if (session is null)
                return new VetoResponseDTO { IsSuccess = false, Message = "The veto has not started yet." };

            var maps = await _context.MatchMaps.Where(mm => mm.MatchId == matchId).ToListAsync();

            if (maps.Any(mm => mm.ResultEnteredAt is not null))
                return new VetoResponseDTO { IsSuccess = false, Message = "A map result is already in, so the veto cannot be reset." };

            if (maps.Count > 0)
                _context.MatchMaps.RemoveRange(maps);

            _context.VetoSteps.RemoveRange(session.Steps);
            _context.VetoSessions.Remove(session);

            await _context.SaveChangesAsync();

            return new VetoResponseDTO
            {
                IsSuccess = true,
                Message = "The veto was reset. Start it again when both captains are ready."
            };
        }

        // The maps in play order: every pick in the order it was picked, then the leftover
        // map as the decider. Bans never become a played map.
        private async Task BuildMatchMapsAsync(Match match, VetoSession session)
        {
            var existing = await _context.MatchMaps.Where(m => m.MatchId == match.Id).ToListAsync();
            // Rebuilding the map list must never erase entered scores. The
            // status and session checks should make this unreachable; if it
            // is reached, refuse loudly instead of wiping results.
            if (existing.Any(m => m.ResultEnteredAt is not null))
                throw new ConflictException(
                    "This match already has map results, so its maps cannot be rebuilt. Reload the match.");
            if (existing.Count > 0)
                _context.MatchMaps.RemoveRange(existing);

            var picks = session.Steps
                .Where(s => s.Action == VetoAction.Pick && s.MapId is not null)
                .OrderBy(s => s.StepNumber)
                .ToList();

            var usedMapIds = session.Steps.Where(s => s.MapId is not null).Select(s => s.MapId!.Value).ToHashSet();

            // Once the decider's side step exists the map is settled: re-deriving it from the active
            // pool dropped it out of the series if the admin deactivated it in between. Sessions
            // created before the step stored a MapId fall back to the name snapshot.
            Map? decider;
            var deciderStep = session.Steps.FirstOrDefault(s => s.IsDeciderSide);

            if (deciderStep is null)
            {
                decider = await _context.Maps
                    .AsNoTracking()
                    .Where(m => m.IsActive && !usedMapIds.Contains(m.Id))
                    .FirstOrDefaultAsync();
            }
            else if (deciderStep.MapId is not null)
            {
                decider = await _context.Maps
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Id == deciderStep.MapId);
            }
            else
            {
                decider = await _context.Maps
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Name == deciderStep.MapName);
            }

            var sides = session.Steps
                .Where(s => s.Action == VetoAction.SidePick && s.Side is not null)
                .ToDictionary(s => s.StepNumber, s => s);

            int mapNumber = 1;

            foreach (var pick in picks)
            {
                sides.TryGetValue(pick.StepNumber + 1, out var sideStep);

                int sideTeamId = sideStep?.TeamId
                    ?? (pick.TeamId == match.TeamAId ? match.TeamBId!.Value : match.TeamAId!.Value);

                _context.MatchMaps.Add(new MatchMap
                {
                    MatchId = match.Id,
                    MapNumber = mapNumber++,
                    MapId = pick.MapId!.Value,
                    MapName = pick.MapName!,
                    SidePickedByTeamId = sideTeamId,
                    PickedSide = sideStep?.Side
                });
            }

            if (decider is not null)
            {
                int otherTeamId = session.FirstPickTeamId;
                var deciderSide = session.Steps.FirstOrDefault(s => s.IsDeciderSide);

                _context.MatchMaps.Add(new MatchMap
                {
                    MatchId = match.Id,
                    MapNumber = mapNumber,
                    MapId = decider.Id,
                    MapName = decider.Name,
                    SidePickedByTeamId = deciderSide?.TeamId ?? otherTeamId,
                    PickedSide = deciderSide?.Side
                });
            }
        }

        // ban, ban, pick, pick, ban, ban for BO1 and BO3, ban, ban, pick, pick, pick, pick for BO5.
        private static List<(bool IsFirstTeam, VetoAction Action)> OrderFor(int bestOf)
        {
            var order = new List<(bool IsFirstTeam, VetoAction Action)>();

            foreach (var step in BaseOrderFor(bestOf))
            {
                order.Add(step);

                if (step.Action == VetoAction.Pick)
                    order.Add((!step.IsFirstTeam, VetoAction.SidePick));
            }

            return order;
        }

        private static List<(bool IsFirstTeam, VetoAction Action)> BaseOrderFor(int bestOf) => bestOf switch
        {
            1 => new()
            {
                (true, VetoAction.Ban), (false, VetoAction.Ban),
                (true, VetoAction.Ban), (false, VetoAction.Ban),
                (true, VetoAction.Ban), (false, VetoAction.Ban)
            },
            3 => new()
            {
                (true, VetoAction.Ban), (false, VetoAction.Ban),
                (true, VetoAction.Pick), (false, VetoAction.Pick),
                (true, VetoAction.Ban), (false, VetoAction.Ban)
            },
            _ => new()
            {
                (true, VetoAction.Ban), (false, VetoAction.Ban),
                (true, VetoAction.Pick), (false, VetoAction.Pick),
                (true, VetoAction.Pick), (false, VetoAction.Pick)
            }
        };

        private async Task<bool> CanViewAsync(Match match, string userId, bool isAdmin)
        {
            if (isAdmin) return true;
            if (match.TeamAId is not null && await IsCaptainOfAsync(match.TeamAId.Value, userId)) return true;
            if (match.TeamBId is not null && await IsCaptainOfAsync(match.TeamBId.Value, userId)) return true;
            return false;
        }

        private async Task<bool> IsCaptainOfAsync(int teamId, string userId)
        {
            return await _context.Teams.AnyAsync(t => t.Id == teamId && t.CaptainUserId == userId);
        }

        private async Task<VetoDTO> BuildDTOAsync(VetoSession session, Match match)
        {
            var teamNames = await _context.Teams
                .AsNoTracking()
                .Where(t => t.Id == match.TeamAId || t.Id == match.TeamBId || t.Id == session.FirstPickTeamId)
                .ToDictionaryAsync(t => t.Id, t => t.Name);

            var activeMaps = await _context.Maps
                .AsNoTracking()
                .Where(m => m.IsActive)
                .OrderBy(m => m.Name)
                .ToListAsync();

            var usedMapIds = session.Steps.Where(s => s.MapId is not null).Select(s => s.MapId!.Value).ToHashSet();

            var maps = await _context.MatchMaps
                .AsNoTracking()
                .Where(m => m.MatchId == match.Id)
                .OrderBy(m => m.MapNumber)
                .ToListAsync();

            var currentStep = session.Steps.FirstOrDefault(s => s.StepNumber == session.CurrentStepNumber);

            return new VetoDTO
            {
                Id = session.Id,
                MatchId = session.MatchId,
                BestOf = match.BestOf,
                State = session.State.ToString(),
                FirstPickTeamId = session.FirstPickTeamId,
                FirstPickTeamName = teamNames.TryGetValue(session.FirstPickTeamId, out var first) ? first : string.Empty,
                OtherTeamId = session.FirstPickTeamId == match.TeamAId ? match.TeamBId ?? 0 : match.TeamAId ?? 0,
                OtherTeamName = teamNames.TryGetValue(
                    session.FirstPickTeamId == match.TeamAId ? match.TeamBId ?? 0 : match.TeamAId ?? 0, out var other)
                    ? other
                    : string.Empty,
                CurrentStepNumber = session.CurrentStepNumber,
                TotalSteps = session.Steps.Count,
                CurrentStepTeamId = session.State == VetoState.InProgress ? currentStep?.TeamId : null,
                CurrentStepAction = session.State == VetoState.InProgress ? currentStep?.Action.ToString() : null,
                StartedAt = session.StartedAt,
                CompletedAt = session.CompletedAt,
                Steps = session.Steps
                    .OrderBy(s => s.StepNumber)
                    .Select(s => new VetoStepDTO
                    {
                        StepNumber = s.StepNumber,
                        TeamId = s.TeamId,
                        TeamName = teamNames.TryGetValue(s.TeamId, out var name) ? name : string.Empty,
                        Action = s.Action.ToString(),
                        MapId = s.MapId,
                        MapName = s.MapName,
                        Side = s.Side?.ToString(),
                        ActedAt = s.ActedAt,
                        ActedByAdmin = s.ActedByAdminId is not null
                    })
                    .ToList(),
                AvailableMaps = activeMaps
                    .Where(m => !usedMapIds.Contains(m.Id))
                    .Select(m => new VetoMapDTO { Id = m.Id, Name = m.Name, ImageUrl = m.ImageUrl })
                    .ToList(),
                Maps = maps.Select(m => new VetoMapResultDTO
                {
                    MapNumber = m.MapNumber,
                    MapId = m.MapId,
                    MapName = m.MapName,
                    SidePickedByTeamId = m.SidePickedByTeamId,
                    PickedSide = m.PickedSide?.ToString()
                }).ToList()
            };
        }

        // UPDLOCK + HOLDLOCK on the one match row, inside the pool
        // lock's transaction (see StartAsync). A plain SELECT through
        // EF would take only a shared lock released at statement end
        // under ReadCommitted; the hints are the point, so this goes
        // through ADO on the context's connection/transaction, the
        // same shape the applock scopes use. The result is discarded:
        // the lock is the product, the re-read after it is EF's.
        private async Task LockMatchRowAsync(int matchId)
        {
            if (!_context.Database.IsSqlServer())
                return;

            var connection = _context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction =
                _context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText =
                "SELECT [Id] FROM [Matches] WITH (UPDLOCK, HOLDLOCK) " +
                "WHERE [Id] = @matchId;";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@matchId";
            parameter.Value = matchId;
            command.Parameters.Add(parameter);
            // Match the EF command timeout: a match row locked longer
            // than that is a stuck writer, and failing frees the pool
            // lock instead of queueing veto starts behind it.
            command.CommandTimeout = 20;
            await command.ExecuteScalarAsync();
        }

        private static bool IsUniqueViolation(DbUpdateException exception) =>
            exception.InnerException is Microsoft.Data.SqlClient.SqlException sql
            && sql.Number is 2601 or 2627;
    }
}
