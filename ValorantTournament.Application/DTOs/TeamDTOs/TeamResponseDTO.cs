namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    public class TeamResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public TeamDTO? Team { get; set; }
    }
}
