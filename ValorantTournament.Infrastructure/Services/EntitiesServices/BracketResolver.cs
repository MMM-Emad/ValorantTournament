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
        public static HashSet<int> DownstreamIds(IEnumerable<Match> matches, Match match) =>
            DownstreamIds(matches.ToDictionary(m => m.Id), match);

        // Overload for callers that already hold the bracket indexed, so the
        // dictionary is built once per operation instead of once per match.
        public static HashSet<int> DownstreamIds(IReadOnlyDictionary<int, Match> byId, Match match)
        {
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
                // The loser of a manual forfeit was dropped into the lower
                // bracket when the forfeit was given. If that loser later
                // withdrew, this match unwinds as a withdrawal forfeit —
                // and the loser used to stay sitting in the lower match
                // even though the match it lost no longer stands. A bye
                // has no loser, and a withdrawal forfeit created by the
                // resolver never placed its loser, so both simply have
                // nobody to pull out below.
                var dropped = advanced is null
                    ? null
                    : advanced == target.TeamAId ? target.TeamBId : target.TeamAId;

                if (target.TeamAId == teamId) target.TeamAId = null;
                else target.TeamBId = null;

                target.Status = MatchStatus.Scheduled;
                target.WinnerTeamId = null;
                target.ConfirmedAt = null;
                target.ScoreEnteredByAdminId = null;

                if (advanced is not null && target.NextMatchId is not null
                    && !await RemoveTeamAsync(context, target.NextMatchId.Value, advanced.Value))
                    return false;

                if (dropped is not null && target.LoserNextMatchId is not null
                    && !await RemoveDroppedLoserAsync(context, target.LoserNextMatchId.Value, dropped.Value))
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

        // Pulls a forfeit loser back out of the lower bracket. Unlike the
        // winner path, absence is success: a withdrawal forfeit created by
        // the resolver never placed its loser, so there may be nobody
        // there to remove. Presence in a played match is still failure —
        // the caller rolls back rather than commit a half-unwound bracket.
        private static async Task<bool> RemoveDroppedLoserAsync(AppDbContext context, int matchId, int teamId)
        {
            var target = await context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (target is null) return true;
            if (target.TeamAId != teamId && target.TeamBId != teamId) return true;
            return await RemoveTeamAsync(context, matchId, teamId);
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

            // Everything is loaded once and resolved in memory, with a single
            // save at the end. This used to reload every match and save once
            // per change — 60-120 round trips on a 32-64 team draw. The
            // entities are tracked, so each pass sees the previous pass's
            // mutations exactly as the reload used to show them.
            var matches = await context.Matches
                .Where(m => m.TournamentId == tournamentId)
                .OrderBy(m => m.Round!.IsLowerBracket)
                .ThenBy(m => m.Round!.RoundNumber)
                .ThenBy(m => m.PositionInRound)
                .ToListAsync();
            var byId = matches.ToDictionary(m => m.Id);
            var matchIds = matches.Select(m => m.Id).ToList();

            // The vetoes and entered maps the resolver may have to cancel or
            // clear, batched up front instead of queried per ended match.
            var openVetoes = await context.VetoSessions
                .Where(v => matchIds.Contains(v.MatchId) && v.State == VetoState.InProgress)
                .ToListAsync();
            var enteredMaps = await context.MatchMaps
                .Where(m => matchIds.Contains(m.MatchId) && m.TeamAScore != null)
                .ToListAsync();

            void CancelOpenVeto(int matchId)
            {
                var open = openVetoes.FirstOrDefault(v => v.MatchId == matchId);
                if (open is not null)
                    open.State = VetoState.Cancelled;
            }

            void ClearEnteredMaps(int matchId)
            {
                foreach (var playedMap in enteredMaps.Where(m => m.MatchId == matchId))
                {
                    playedMap.TeamAScore = null;
                    playedMap.TeamBScore = null;
                    playedMap.WinnerTeamId = null;
                    playedMap.ResultEnteredByAdminId = null;
                    playedMap.ResultEnteredAt = null;
                }
            }

            // Same rule as PlaceTeamAsync, against the in-memory bracket.
            bool PlaceTeam(int matchId, int teamId)
            {
                if (!byId.TryGetValue(matchId, out var target)) return false;
                if (target.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit) return false;
                if (target.TeamAId == teamId || target.TeamBId == teamId) return true;

                if (target.TeamAId is null) target.TeamAId = teamId;
                else if (target.TeamBId is null) target.TeamBId = teamId;
                else return false;

                if (target.TeamAId is not null && target.TeamBId is not null)
                    target.Status = MatchStatus.AwaitingResult;

                return true;
            }

            void Forfeit(Match match, int winnerTeamId)
            {
                // A forfeit is a clean sweep: 1-0 in a BO1, 2-0 in a BO3, 3-0 in a BO5.
                int needed = match.BestOf / 2 + 1;
                bool winnerIsTeamA = match.TeamAId == winnerTeamId;

                match.Status = MatchStatus.Forfeit;
                match.WinnerTeamId = winnerTeamId;
                CancelOpenVeto(match.Id);
                match.ConfirmedAt = DateTime.UtcNow;
                match.ScoreEnteredByAdminId = actorUserId;

                ClearEnteredMaps(match.Id);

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

                if (match.NextMatchId is not null && !PlaceTeam(match.NextMatchId.Value, winnerTeamId))
                    throw new ConflictException(
                        "The surviving team could not be placed in the next match — it is full or already over. " +
                        "Nothing was saved; reload the bracket and check that match first.");
            }

            // One change per pass, so a big draw needs a pass per match: a flat cap of 60 stopped a
            // 128-slot bracket four matches short, and the draw still returned success. The cap is
            // sized to the bracket now, and it is only there so a bug cannot spin forever.
            var maxPasses = matches.Count * 3 + 20;

            bool changed = true;
            int guard = 0;

            while (changed && guard++ < maxPasses)
            {
                changed = false;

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
                        CancelOpenVeto(abandoned.Id);
                        abandoned.ConfirmedAt = DateTime.UtcNow;
                        ClearEnteredMaps(abandoned.Id);
                    }
                    else
                    {
                        var survivorId = teamAWithdrawn
                            ? abandoned.TeamBId!.Value
                            : abandoned.TeamAId!.Value;

                        Forfeit(abandoned, survivorId);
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
                    CancelOpenVeto(match.Id);
                    match.ConfirmedAt = DateTime.UtcNow;
                    changed = true;

                    if (!teamWithdrew && team is not null && match.NextMatchId is not null
                        && !PlaceTeam(match.NextMatchId.Value, team.Value))
                        throw new ConflictException(
                            "A bye winner could not be placed in the next match — it is full or already over. " +
                            "Nothing was saved; reload the bracket and check that match first.");

                    break;
                }
            }

            await context.SaveChangesAsync();
        }

        public static async Task<bool> AllMatchesFinishedAsync(AppDbContext context, int tournamentId)
        {
            var statuses = await context.Matches
                .Where(m => m.TournamentId == tournamentId)
                .Select(m => m.Status)
                .ToListAsync();

            return statuses.Count > 0 && statuses.All(s => s is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit);
        }

    }
}
