using System.Text.Json.Serialization;

namespace ValorantTournament.Application.DTOs.MatchDTOs
{
    public class MatchMapDTO
    {
        public int MapNumber { get; set; }
        public int MapId { get; set; }
        public string MapName { get; set; } = null!;
        public int? SidePickedByTeamId { get; set; }
        public string? PickedSide { get; set; }
        public int? WinnerTeamId { get; set; }

        // Null until the admin approves this map's result.
        public int? TeamAScore { get; set; }
        public int? TeamBScore { get; set; }
        public DateTime? ResultEnteredAt { get; set; }
    }

    public class MatchDTO
    {
        public int Id { get; set; }
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = null!;
        public string TournamentSlug { get; set; } = string.Empty;

        public int RoundId { get; set; }
        public string RoundName { get; set; } = null!;
        public int RoundNumber { get; set; }
        public bool IsLowerBracket { get; set; }
        public int PositionInRound { get; set; }

        public int BestOf { get; set; }

        public int? TeamAId { get; set; }
        public string? TeamAName { get; set; }
        public int? TeamBId { get; set; }
        public string? TeamBName { get; set; }

        // So a captain's page can tell which side is theirs from the
        // match alone. Resolving it used to mean downloading every team
        // in the tournament (listTeams) on the veto page. Captain ids
        // are already public in the team list DTO, and a viewer-relative
        // field would poison the shared public-read cache. Only the
        // single-match read populates them: in the bracket/match-list
        // payloads hundreds of poorly compressible GUIDs would ride
        // along for spectators who never read them, so those paths
        // leave them null.
        // Omitted entirely when null, so the bracket/list payloads do
        // not even carry the field names per match.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TeamACaptainUserId { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TeamBCaptainUserId { get; set; }

        public DateTime? ScheduledAt { get; set; }
        // The match's own override, separate from the effective time above
        // (which falls back to the round). Editing shows this one, so a
        // save-without-change cannot pin the round time onto the match and
        // Clear actually clears something.
        public DateTime? OwnScheduledAt { get; set; }
        public bool ScheduledAtInherited { get; set; }

        // Closed until the match (or its round) has a time that has arrived.
        public bool IsLocked { get; set; }
        public string Status { get; set; } = null!;

        public int? WinnerTeamId { get; set; }
        public string? WinnerName { get; set; }

        public int TeamAScore { get; set; }
        public int TeamBScore { get; set; }

        // Live series score while the match is still being played.
        public int TeamAMapWins { get; set; }
        public int TeamBMapWins { get; set; }

        public int? NextMatchId { get; set; }
        public int? LoserNextMatchId { get; set; }

        public DateTime? ConfirmedAt { get; set; }
        public bool ResultLocked { get; set; }
        public bool CanRevert { get; set; }

        public List<MatchMapDTO> Maps { get; set; } = new();
    }

    public class MatchListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<MatchDTO> Matches { get; set; } = new();
    }

    public class MatchResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public MatchDTO? Match { get; set; }
        // Internal only, never serialized: every match this change
        // touched (the match itself plus its downstream winner/loser
        // closure), so the controller can push MatchChanged/
        // VetoChanged to those rooms too. Without it the captains
        // placed into the next match — or pulled back out of it by a
        // revert — sat on a stale page until a manual refresh.
        [JsonIgnore]
        public List<int> AffectedMatchIds { get; set; } = new();
    }

    public class EnterMapResultDTO
    {
        public int TeamAScore { get; set; }
        public int TeamBScore { get; set; }
    }

    public class ForfeitMatchDTO
    {
        public int WinnerTeamId { get; set; }
    }

    public class SetMatchTimeDTO
    {
        public DateTime? ScheduledAt { get; set; }
    }

    public class RevertMatchDTO
    {
        public string? Reason { get; set; }
    }

    public class MatchResultLogListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<MatchResultLogDTO> Logs { get; set; } = new();
    }

    public class MatchResultLogDTO
    {
        public int Id { get; set; }
        public int TeamAScore { get; set; }
        public int TeamBScore { get; set; }
        public int? WinnerTeamId { get; set; }
        public string? ScreenshotUrl { get; set; }
        public string EnteredByAdminId { get; set; } = null!;
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
