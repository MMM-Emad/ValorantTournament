using System.Text.Json.Serialization;
using ValorantTournament.Application.DTOs.MatchDTOs;

namespace ValorantTournament.Application.DTOs.BracketDTOs
{
    public class BracketRoundDTO
    {
        public int Id { get; set; }
        public int RoundNumber { get; set; }
        public string Name { get; set; } = null!;
        public bool IsLowerBracket { get; set; }
        public int BestOf { get; set; }
        public DateTime? ScheduledAt { get; set; }
        public List<MatchDTO> Matches { get; set; } = new();
    }

    public class BracketDTO
    {
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = null!;
        public bool HasLowerBracket { get; set; }
        public DateTime? BracketGeneratedAt { get; set; }
        public DateTime? BracketPublishedAt { get; set; }
        public int TeamCount { get; set; }
        public List<BracketRoundDTO> UpperBracket { get; set; } = new();
        public List<BracketRoundDTO> LowerBracket { get; set; } = new();
        public MatchDTO? GrandFinal { get; set; }
        public int? GrandFinalRoundId { get; set; }
        public DateTime? GrandFinalRoundScheduledAt { get; set; }
    }

    public class BracketResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public BracketDTO? Bracket { get; set; }
        // Internal only, never serialized: every match in the round
        // whose time moved, so the controller can push MatchChanged/
        // VetoChanged to those rooms. Without it a captain waiting on
        // a locked match never saw it open (or move) live.
        [JsonIgnore]
        public List<int> AffectedMatchIds { get; set; } = new();
    }

    public class GenerateBracketDTO
    {
        // Set true to wipe the existing bracket and draw again. Only allowed while no match has been played.
        public bool Regenerate { get; set; }
    }

    public class SetRoundTimeDTO
    {
        public DateTime? ScheduledAt { get; set; }
    }

    public class StandingRowDTO
    {
        public int TeamId { get; set; }
        public string TeamName { get; set; } = null!;
        public int Played { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public int MapWins { get; set; }
        public int MapLosses { get; set; }
        public int MapDiff { get; set; }
        public string Status { get; set; } = null!;
    }

    public class StandingsResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<StandingRowDTO> Standings { get; set; } = new();
    }
}
