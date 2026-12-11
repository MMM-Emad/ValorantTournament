using Microsoft.EntityFrameworkCore;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    internal static class BracketResolver
    {
        public static async Task PlaceTeamAsync(AppDbContext context, int matchId, int teamId)
        {
            var target = await context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (target is null) return;
            if (target.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit) return;
            if (target.TeamAId == teamId || target.TeamBId == teamId) return;

            if (target.TeamAId is null) target.TeamAId = teamId;
            else if (target.TeamBId is null) target.TeamBId = teamId;
            else return;

            if (target.TeamAId is not null && target.TeamBId is not null)
                target.Status = MatchStatus.AwaitingResult;
        }

        public static async Task RemoveTeamAsync(AppDbContext context, int matchId, int teamId)
        {
            var target = await context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (target is null) return;
            if (target.Status is MatchStatus.Done or MatchStatus.Bye or MatchStatus.Forfeit) return;

            if (target.TeamAId == teamId) target.TeamAId = null;
            else if (target.TeamBId == teamId) target.TeamBId = null;
            else return;

            if (target.TeamAId is null || target.TeamBId is null)
                target.Status = MatchStatus.Scheduled;
        }

        // A match with both teams waits to be played. A match whose feeders have all finished
        // with a side still empty is a bye, and its team moves on. Loops until nothing changes.
        public static async Task ResolveAsync(AppDbContext context, int tournamentId)
        {
            bool changed = true;
            int guard = 0;

            while (changed && guard++ < 60)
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
    }

}
