namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    public class TournamentResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public TournamentDTO? Tournament { get; set; }
    }
}
