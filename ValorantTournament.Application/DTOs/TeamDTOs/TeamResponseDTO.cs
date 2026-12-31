using System.Text.Json.Serialization;

namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    public class TeamResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public TeamDTO? Team { get; set; }
        // Internal only, never serialized: every match this change
        // touched (every match the team stood in plus their downstream
        // winner/loser closures), so the controller can push MatchChanged/
        // VetoChanged to those rooms too. Without it the captains
        // placed into the next match — or pulled back out of it by a
        // revert — sat on a stale page until a manual refresh.
        [JsonIgnore]
        public List<int> AffectedMatchIds { get; set; } = new();
    }
}
