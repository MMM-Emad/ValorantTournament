using Microsoft.EntityFrameworkCore;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    internal static class BracketResolver
    {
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


        public static async Task RemoveTeamAsync(AppDbContext context, int matchId, int teamId)
        {
            var target = await context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (target is null) return;

            // A played match cannot be unwound from here; its own result has to be reverted first.
            if (target.Status is MatchStatus.Done or MatchStatus.Forfeit) return;

            // A bye means this team walked through on its own. Undo the bye and take the team
            // back out of the match it was pushed into, so the bracket can be recomputed.
            if (target.Status == MatchStatus.Bye)
            {
                if (target.TeamAId != teamId && target.TeamBId != teamId) return;

                var advanced = target.WinnerTeamId;

                if (target.TeamAId == teamId) target.TeamAId = null;
                else target.TeamBId = null;

                target.Status = MatchStatus.Scheduled;
                target.WinnerTeamId = null;
                target.ConfirmedAt = null;

                if (advanced is not null && target.NextMatchId is not null)
                    await RemoveTeamAsync(context, target.NextMatchId.Value, advanced.Value);

                return;
            }


            if (target.TeamAId == teamId) target.TeamAId = null;
            else if (target.TeamBId == teamId) target.TeamBId = null;
            else return;

            if (target.TeamAId is null || target.TeamBId is null)
                target.Status = MatchStatus.Scheduled;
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
                    var survivorId = withdrawn.Contains(abandoned.TeamAId!.Value)
                        ? abandoned.TeamBId!.Value
                        : abandoned.TeamAId!.Value;

                    await ForfeitAsync(context, abandoned, survivorId, actorUserId);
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

                    match.Status = MatchStatus.Bye;
                    match.WinnerTeamId = team;
                    match.ConfirmedAt = DateTime.UtcNow;
                    changed = true;

                    if (team is not null && match.NextMatchId is not null)
                        await PlaceTeamAsync(context, match.NextMatchId.Value, team.Value);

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

        private static async Task ForfeitAsync(AppDbContext context, Match match, int winnerTeamId, string? actorUserId)
        {
            // A forfeit is a clean sweep: 1-0 in a BO1, 2-0 in a BO3, 3-0 in a BO5.
            int needed = match.BestOf / 2 + 1;
            bool winnerIsTeamA = match.TeamAId == winnerTeamId;

            match.Status = MatchStatus.Forfeit;
            match.WinnerTeamId = winnerTeamId;
            match.ConfirmedAt = DateTime.UtcNow;
            match.ScoreEnteredByAdminId = actorUserId;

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

            if (match.NextMatchId is not null)
                await PlaceTeamAsync(context, match.NextMatchId.Value, winnerTeamId);

            await context.SaveChangesAsync();
        }
    }
}
