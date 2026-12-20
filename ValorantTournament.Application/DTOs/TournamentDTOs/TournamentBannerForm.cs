using Microsoft.AspNetCore.Http;

namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    // The admin's banner upload. The file itself is checked in the service.
    public class TournamentBannerForm
    {
        public IFormFile? Banner { get; set; }
    }
}
