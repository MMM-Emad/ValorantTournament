using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    internal static class BracketResolver
    {
        // Every match reachable from this one by following winner/loser links, through byes.
        // A team can walk several rounds without playing, so anything that asks "what depends
        // on this result" has to walk the whole graph, not just the next match.
        public static HashSet<int> DownstreamIds(IEnumerable<Match> matches, Match match)
        {
            var byId = matches.ToDictionary(m => m.Id);
            var seen = new HashSet<int>();
            var queue = new Queue<int>();

            if (match.NextMatchId is not null) queue.Enqueue(match.NextMatchId.Value);
            if (match.LoserNextMatchId is not null) queue.Enqueue(match.LoserNextMatchId.Value);

            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                if (!seen.Add(id)) continue;
                if (!byId.TryGetValue(id, out var next)) continue;

                if (next.NextMatchId is not null) queue.Enqueue(next.NextMatchId.Value);
                if (next.LoserNextMatchId is not null) queue.Enqueue(next.LoserNextMatchId.Value);
            }

            return seen;
        }

        // Returns false when the team could not be placed: the target match is already over, or both
        // of its slots are taken. A team that cannot be placed used to disappear from the bracket
        // with nothing written anywhere, so the callers that decide a match now log it.
        public static async Task<bool> PlaceTeamAsync(AppDbContext context, int matchId, int teamId)
        {
            var target = await context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (target is null) return false;
            if (target.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit) return false;
            if (target.TeamAId == teamId || target.TeamBId == teamId) return true;

            if (target.TeamAId is null) target.TeamAId = teamId;
            else if (target.TeamBId is null) target.TeamBId = teamId;
            else return false;

            if (target.TeamAId is not null && target.TeamBId is not null)
                target.Status = MatchStatus.AwaitingResult;

            return true;
        }


        // A forfeit whose loser has withdrawn was never played: the survivor only
        // walked through because the other side left. It unwinds like a bye, so
        // correcting an earlier result can still pull the survivor back out.
        // (A manual forfeit whose loser later withdraws looks the same and is
        // treated the same way, which is harmless for the same reason.)
        public static bool IsWithdrawalForfeit(Match match, IReadOnlySet<int> withdrawnTeamIds)
        {
            if (match.Status != MatchStatus.Forfeit || match.WinnerTeamId is null) return false;
            var loserId = match.WinnerTeamId == match.TeamAId ? match.TeamBId
                : match.WinnerTeamId == match.TeamBId ? match.TeamAId
                : null;
            return loserId is not null && withdrawnTeamIds.Contains(loserId.Value);
        }

        // False when the team could not be taken out because the match it sits in
        // has already been played (or is gone): the caller must not carry on as if
        // the bracket was unwound. It used to return silently, so a revert racing
        // a downstream result committed a bracket with the old team still in it.
        public static async Task<bool> RemoveTeamAsync(AppDbContext context, int matchId, int teamId)
        {
            var target = await context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (target is null) return false;

            // A played match cannot be unwound from here; its own result has to be reverted first.
            // A forfeit with no winner (both teams withdrew), and a forfeit caused by a
            // withdrawal, were never played, so they unwind like a bye instead. Without
            // that, a wrong result feeding a withdrawal forfeit could never be corrected:
            // the forfeit locked the earlier match, and reverting the forfeit itself was
            // refused because the team had withdrawn.
            if (target.Status == MatchStatus.Done) return false;
            if (target.Status == MatchStatus.Forfeit && target.WinnerTeamId is not null)
            {
                var loserId = target.WinnerTeamId == target.TeamAId ? target.TeamBId : target.TeamAId;
                bool loserWithdrew = loserId is not null && await context.Teams.AnyAsync(t =>
                    t.Id == loserId.Value && t.Status == TeamStatus.Withdrawn);
                if (!loserWithdrew) return false;
            }

            // A bye means this team walked through on its own. Undo the bye and take the team
            // back out of the match it was pushed into, so the bracket can be recomputed.
            if (target.Status == MatchStatus.Bye || target.Status == MatchStatus.Forfeit)
            {
                if (target.TeamAId != teamId && target.TeamBId != teamId) return false;

                var advanced = target.WinnerTeamId;

                if (target.TeamAId == teamId) target.TeamAId = null;
                else target.TeamBId = null;

                target.Status = MatchStatus.Scheduled;
                target.WinnerTeamId = null;
                target.ConfirmedAt = null;
                target.ScoreEnteredByAdminId = null;

                if (advanced is not null && target.NextMatchId is not null
                    && !await RemoveTeamAsync(context, target.NextMatchId.Value, advanced.Value))
                    return false;

                return true;
            }


            if (target.TeamAId == teamId) target.TeamAId = null;
            else if (target.TeamBId == teamId) target.TeamBId = null;
            else return false;

            if (target.TeamAId is null || target.TeamBId is null)
                target.Status = MatchStatus.Scheduled;

            return true;
        }

        // A match with both teams waits to be played. A match whose feeders have all finished
        // with a side still empty is a bye, and its team moves on. Loops until nothing changes.
        public static async Task ResolveAsync(AppDbContext context, int tournamentId, string? actorUserId = null)
        {
            // A team that withdrew counts as a loss, so its open matches go to the other side.
            var withdrawn = await context.Teams
                .Where(t => t.TournamentId == tournamentId && t.Status == TeamStatus.Withdrawn)
                .Select(t => t.Id)
                .ToListAsync();

            // One change per pass, so a big draw needs a pass per match: a flat cap of 60 stopped a
            // 128-slot bracket four matches short, and the draw still returned success. The cap is
            // sized to the bracket now, and it is only there so a bug cannot spin forever.
            var matchCount = await context.Matches.CountAsync(m => m.TournamentId == tournamentId);
            var maxPasses = matchCount * 3 + 20;

            bool changed = true;
            int guard = 0;

            while (changed && guard++ < maxPasses)
            {
                changed = false;

                var matches = await context.Matches
                    .Where(m => m.TournamentId == tournamentId)
                    .OrderBy(m => m.Round!.IsLowerBracket)
                    .ThenBy(m => m.Round!.RoundNumber)
                    .ThenBy(m => m.PositionInRound)
                    .ToListAsync();

                var finished = matches
                    .Where(m => m.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit)
                    .Select(m => m.Id)
                    .ToHashSet();

                var abandoned = withdrawn.Count == 0
                    ? null
                    : matches.FirstOrDefault(m =>
                        (m.Status is MatchStatus.Scheduled or MatchStatus.AwaitingResult) &&
                        m.TeamAId is not null && m.TeamBId is not null &&
                        (withdrawn.Contains(m.TeamAId.Value) || withdrawn.Contains(m.TeamBId.Value)));

                if (abandoned is not null)
                {
                    bool teamAWithdrawn = withdrawn.Contains(abandoned.TeamAId!.Value);
                    bool teamBWithdrawn = withdrawn.Contains(abandoned.TeamBId!.Value);

                    if (teamAWithdrawn && teamBWithdrawn)
                    {
                        // Nobody is left to advance. The match finishes with no winner, and
                        // the next match treats this side as empty, like a bye that never was.
                        abandoned.Status = MatchStatus.Forfeit;
                        abandoned.WinnerTeamId = null;
                        await CancelOpenVetoAsync(context, abandoned.Id);
                        abandoned.ConfirmedAt = DateTime.UtcNow;
                        await ClearEnteredMapsAsync(context, abandoned.Id);
                        await context.SaveChangesAsync();
                    }
                    else
                    {
                        var survivorId = teamAWithdrawn
                            ? abandoned.TeamBId!.Value
                            : abandoned.TeamAId!.Value;

                        await ForfeitAsync(context, abandoned, survivorId, actorUserId);
                    }

                    changed = true;
                    continue;
                }

                // A match with both teams is ready to be played, whoever put them there.
                var playableNow = matches.FirstOrDefault(m =>
                    m.Status == MatchStatus.Scheduled && m.TeamAId is not null && m.TeamBId is not null);

                if (playableNow is not null)
                {
                    playableNow.Status = MatchStatus.AwaitingResult;
                    await context.SaveChangesAsync();
                    changed = true;
                    continue;
                }

                foreach (var match in matches)
                {
                    if (match.Status != MatchStatus.Scheduled) continue;
                    if (match.TeamAId is not null && match.TeamBId is not null) continue;

                    var feeders = matches
                        .Where(m => m.NextMatchId == match.Id || m.LoserNextMatchId == match.Id)
                        .ToList();

                    bool ready;
                    if (match.TeamAId is null && match.TeamBId is null)
                        ready = feeders.Count > 0 && feeders.All(f => finished.Contains(f.Id));
                    else
                        ready = feeders.All(f => finished.Contains(f.Id));

                    if (!ready) continue;

                    var team = match.TeamAId ?? match.TeamBId;

                    // A withdrawn team alone in a match is not a bye winner: it already left,
                    // so the match finishes with nobody advancing. Without this a withdrawn
                    // team could chain byes through a lower bracket and finish as champion.
                    bool teamWithdrew = team is not null && withdrawn.Contains(team.Value);

                    match.Status = MatchStatus.Bye;
                    match.WinnerTeamId = teamWithdrew ? null : team;
                    await CancelOpenVetoAsync(context, match.Id);
                    match.ConfirmedAt = DateTime.UtcNow;
                    changed = true;

                    if (!teamWithdrew && team is not null && match.NextMatchId is not null
                        && !await PlaceTeamAsync(context, match.NextMatchId.Value, team.Value))
                        throw new ConflictException(
                            "A bye winner could not be placed in the next match — it is full or already over. " +
                            "Nothing was saved; reload the bracket and check that match first.");

                    await context.SaveChangesAsync();
                    break;
                }
            }
        }

        public static async Task<bool> AllMatchesFinishedAsync(AppDbContext context, int tournamentId)
        {
            var statuses = await context.Matches
                .Where(m => m.TournamentId == tournamentId)
                .Select(m => m.Status)
                .ToListAsync();

            return statuses.Count > 0 && statuses.All(s => s is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit);
        }

        // A forfeit is recorded as a clean sweep, the same as when an admin gives
        // one by hand. Maps entered before a team withdrew would still show on the
        // match and inflate map difference, so they are cleared. Queried per match
        // here rather than included for every match in every resolve pass.
        // A match the resolver ends (forfeit or bye) takes any running veto
        // with it, so captains cannot keep acting on a decided match.
        private static async Task CancelOpenVetoAsync(AppDbContext context, int matchId)
        {
            var open = await context.VetoSessions
                .FirstOrDefaultAsync(s => s.MatchId == matchId && s.State == VetoState.InProgress);
            if (open is not null)
                open.State = VetoState.Cancelled;
        }

        private static async Task ClearEnteredMapsAsync(AppDbContext context, int matchId)
        {
            foreach (var playedMap in await context.MatchMaps
                .Where(m => m.MatchId == matchId && m.TeamAScore != null)
                .ToListAsync())
            {
                playedMap.TeamAScore = null;
                playedMap.TeamBScore = null;
                playedMap.WinnerTeamId = null;
                playedMap.ResultEnteredByAdminId = null;
                playedMap.ResultEnteredAt = null;
            }
        }

        private static async Task ForfeitAsync(AppDbContext context, Match match, int winnerTeamId, string? actorUserId)
        {
            // A forfeit is a clean sweep: 1-0 in a BO1, 2-0 in a BO3, 3-0 in a BO5.
            int needed = match.BestOf / 2 + 1;
            bool winnerIsTeamA = match.TeamAId == winnerTeamId;

            match.Status = MatchStatus.Forfeit;
            match.WinnerTeamId = winnerTeamId;
            await CancelOpenVetoAsync(context, match.Id);
            match.ConfirmedAt = DateTime.UtcNow;
            match.ScoreEnteredByAdminId = actorUserId;

            await ClearEnteredMapsAsync(context, match.Id);

            if (actorUserId is not null)
            {
                context.MatchResultLogs.Add(new MatchResultLog
                {
                    MatchId = match.Id,
                    EnteredByAdminId = actorUserId,
                    TeamAScore = winnerIsTeamA ? needed : 0,
                    TeamBScore = winnerIsTeamA ? 0 : needed,
                    WinnerTeamId = winnerTeamId,
                    CreatedAt = DateTime.UtcNow
                });
            }

            if (match.NextMatchId is not null
                && !await PlaceTeamAsync(context, match.NextMatchId.Value, winnerTeamId))
                throw new ConflictException(
                    "The surviving team could not be placed in the next match — it is full or already over. " +
                    "Nothing was saved; reload the bracket and check that match first.");

            await context.SaveChangesAsync();
        }
    }
}
