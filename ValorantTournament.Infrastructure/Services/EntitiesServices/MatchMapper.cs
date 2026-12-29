using ValorantTournament.Application.DTOs.MatchDTOs;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // Shared shape for the bracket, the match page and the admin screens, so a match
    // looks the same everywhere it is returned.
    internal static class MatchMapper
    {
        public static MatchDTO ToDTO(
            Match match,
            Dictionary<int, string> teamNames,
            Dictionary<int, (int TeamAScore, int TeamBScore)> scores,
            HashSet<int> lockedMatches,
            IReadOnlySet<int>? withdrawnTeamIds = null,
            Dictionary<int, string>? captainUserIds = null)
        {
            // The latest log entry is only the score while the match stands
            // decided. Mid-series it can be stale: removing the last map
            // writes a partial-score log row, and later map entries write
            // no log until the series ends, so an AwaitingResult match
            // would keep showing that partial score (2-0 at a live 2-2).
            // Live series read TeamAMapWins/TeamBMapWins instead. A match
            // unwound back to Scheduled — or turned into a Bye — likewise
            // still has its old result in the append-only log, and showing
            // that 2-0 on an empty card said a result existed where none
            // does. The log itself stays readable in the result history.
            var score = match.Status is MatchStatus.Done or MatchStatus.Forfeit
                        && scores.TryGetValue(match.Id, out var s)
                ? s
                : (TeamAScore: 0, TeamBScore: 0);

            return new MatchDTO
            {
                Id = match.Id,
                TournamentId = match.TournamentId,
                TournamentName = match.Tournament?.Name ?? string.Empty,
                TournamentSlug = match.Tournament?.Slug ?? string.Empty,
                RoundId = match.RoundId,
                RoundName = match.Round?.Name ?? string.Empty,
                RoundNumber = match.Round?.RoundNumber ?? 0,
                IsLowerBracket = match.Round?.IsLowerBracket ?? false,
                PositionInRound = match.PositionInRound,
                BestOf = match.BestOf,
                TeamAId = match.TeamAId,
                TeamAName = NameOf(teamNames, match.TeamAId),
                TeamBId = match.TeamBId,
                TeamBName = NameOf(teamNames, match.TeamBId),
                TeamACaptainUserId = captainUserIds is null ? null : NameOf(captainUserIds, match.TeamAId),
                TeamBCaptainUserId = captainUserIds is null ? null : NameOf(captainUserIds, match.TeamBId),
                ScheduledAt = match.ScheduledAt ?? match.Round?.ScheduledAt,
                OwnScheduledAt = match.ScheduledAt,
                ScheduledAtInherited = match.ScheduledAt is null && match.Round?.ScheduledAt is not null,
                IsLocked = MatchSchedule.IsLocked(match, DateTime.UtcNow),
                Status = match.Status.ToString(),
                WinnerTeamId = match.WinnerTeamId,
                WinnerName = NameOf(teamNames, match.WinnerTeamId),
                TeamAScore = score.TeamAScore,
                TeamBScore = score.TeamBScore,
                TeamAMapWins = match.Maps.Count(m => m.WinnerTeamId is not null && m.WinnerTeamId == match.TeamAId),
                TeamBMapWins = match.Maps.Count(m => m.WinnerTeamId is not null && m.WinnerTeamId == match.TeamBId),
                NextMatchId = match.NextMatchId,
                LoserNextMatchId = match.LoserNextMatchId,
                ConfirmedAt = match.ConfirmedAt,
                ResultLocked = lockedMatches.Contains(match.Id),
                // Mirrors RevertResultAsync's refusals so the UI never offers
                // a revert the server always rejects (any decided match with
                // a since-withdrawn team on either side).
                CanRevert = match.WinnerTeamId is not null
                    && match.Status is MatchStatus.Done or MatchStatus.Forfeit
                    && !lockedMatches.Contains(match.Id)
                    && !(withdrawnTeamIds is not null
                        && ((match.TeamAId is not null && withdrawnTeamIds.Contains(match.TeamAId.Value))
                            || (match.TeamBId is not null && withdrawnTeamIds.Contains(match.TeamBId.Value)))),
                Maps = match.Maps
                    .OrderBy(m => m.MapNumber)
                    .Select(m => new MatchMapDTO
                    {
                        MapNumber = m.MapNumber,
                        MapId = m.MapId,
                        MapName = m.MapName,
                        SidePickedByTeamId = m.SidePickedByTeamId,
                        PickedSide = m.PickedSide?.ToString(),
                        WinnerTeamId = m.WinnerTeamId,
                        TeamAScore = m.TeamAScore,
                        TeamBScore = m.TeamBScore,
                        ResultEnteredAt = m.ResultEnteredAt
                    })
                    .ToList()
            };
        }

        private static string? NameOf(Dictionary<int, string> names, int? teamId) =>
            teamId is not null && names.TryGetValue(teamId.Value, out var name) ? name : null;

        // A result is locked once a match that depends on it has been played: the admin
        // has to revert those first, there is no silent cascade. The dependency is
        // transitive — a winner can walk through a bye into a match two rounds away, and
        // reverting the original result would leave that played match holding a team that
        // no longer belongs there. A map result entered downstream locks it too, even
        // before the series is decided. A forfeit with no winner (both teams withdrew),
        // and a forfeit caused by a withdrawal, were never played, so they do not lock
        // anything either: the survivor can be pulled back out when an earlier result
        // is corrected. Anything actually played further downstream still locks.
        public static HashSet<int> LockedMatches(
            IEnumerable<Match> matches, IReadOnlySet<int> withdrawnTeamIds)
        {
            var all = matches.ToList();

            // One pass building parent links, then a reverse walk from every
            // played match up to its ancestors: a match is locked exactly
            // when a played match sits downstream of it. This used to call
            // DownstreamIds per match, and that rebuilt an id dictionary of
            // the whole bracket on every call — O(N^2) dictionary inserts
            // (about a million on a 1,022-match double-elimination bracket)
            // for every bracket/match-list request.
            var parents = new Dictionary<int, List<int>>();
            foreach (var m in all)
            {
                if (m.NextMatchId is not null) AddParent(m.NextMatchId.Value, m.Id);
                if (m.LoserNextMatchId is not null) AddParent(m.LoserNextMatchId.Value, m.Id);
            }

            void AddParent(int childId, int parentId)
            {
                if (!parents.TryGetValue(childId, out var list))
                    parents[childId] = list = new List<int>();
                list.Add(parentId);
            }

            var locked = new HashSet<int>();
            var queue = new Queue<int>();
            foreach (var m in all)
            {
                bool played = m.Status == MatchStatus.Done
                    || (m.Status == MatchStatus.Forfeit && m.WinnerTeamId is not null
                        && !BracketResolver.IsWithdrawalForfeit(m, withdrawnTeamIds))
                    || m.Maps.Any(map => map.ResultEnteredAt != null);
                if (played) queue.Enqueue(m.Id);
            }

            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                if (!parents.TryGetValue(id, out var feeders)) continue;
                foreach (var feeder in feeders)
                    if (locked.Add(feeder))
                        queue.Enqueue(feeder);
            }

            return locked;
        }

        public static Dictionary<int, (int TeamAScore, int TeamBScore)> LatestScores(IEnumerable<MatchResultLog> logs) =>
            LatestScores(logs.Select(l => (l.MatchId, l.TeamAScore, l.TeamBScore, l.CreatedAt, l.Id)));

        // Projection-fed twin: the bracket/match-list reads only need the
        // latest score per match, so they select these five columns
        // instead of loading every log row with its note and admin id.
        public static Dictionary<int, (int TeamAScore, int TeamBScore)> LatestScores(
            IEnumerable<(int MatchId, int TeamAScore, int TeamBScore, DateTime CreatedAt, int Id)> rows) =>
            rows
                .GroupBy(l => l.MatchId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var last = g.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id).First();
                        return (TeamAScore: last.TeamAScore, TeamBScore: last.TeamBScore);
                    });
    }

}
