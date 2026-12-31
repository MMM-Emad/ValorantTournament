using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // A match opens at its own time, or at the time the admin set for its round.
    // No time at all means the match stays closed: the round has to be scheduled first.
    internal static class MatchSchedule
    {
        public static DateTime? OpensAt(Match match) => match.ScheduledAt ?? match.Round?.ScheduledAt;

        public static bool IsOpen(Match match, DateTime utcNow)
        {
            var opensAt = OpensAt(match);
            if (opensAt is null) return false;

            // Times are stored as UTC; datetime2 drops the Kind, so put it back before comparing.
            var opensAtUtc = DateTime.SpecifyKind(opensAt.Value, DateTimeKind.Utc);
            return opensAtUtc <= utcNow;
        }

        public static bool IsPublished(Match match) => match.Tournament?.BracketPublishedAt is not null;

        // Why a player cannot open this match right now, or null when they can.
        public static string? BlockedReason(Match match, DateTime utcNow)
        {
            if (match.Tournament is not null && match.Tournament.BracketPublishedAt is null)
                return "The bracket has not been published yet.";

            return IsLocked(match, utcNow) ? LockedMessage(match) : null;
        }

        // The same answer from projected facts, for callers that load
        // the match without Include(Round)/Include(Tournament) — the
        // veto paths, where the includes dragged the whole tournament
        // row (Rules text included) in to read two fields.
        public static string? BlockedReason(
            MatchStatus status, DateTime? opensAt,
            DateTime? bracketPublishedAt, DateTime utcNow)
        {
            if (bracketPublishedAt is null)
                return "The bracket has not been published yet.";

            var locked = status is not (MatchStatus.Done or MatchStatus.Forfeit or MatchStatus.Bye)
                && (opensAt is null
                    || DateTime.SpecifyKind(opensAt.Value, DateTimeKind.Utc) > utcNow);
            if (!locked)
                return null;

            return opensAt is null
                ? "This match has no time yet. The admin has to schedule the round first."
                : $"This match opens at {DateTime.SpecifyKind(opensAt.Value, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC.";
        }

        public static bool IsLocked(Match match, DateTime utcNow) =>
            match.Status is not (MatchStatus.Done or MatchStatus.Forfeit or MatchStatus.Bye)
            && !IsOpen(match, utcNow);

        public static string LockedMessage(Match match)
        {
            var opensAt = OpensAt(match);

            return opensAt is null
                ? "This match has no time yet. The admin has to schedule the round first."
                : $"This match opens at {DateTime.SpecifyKind(opensAt.Value, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC.";
        }
    }

}