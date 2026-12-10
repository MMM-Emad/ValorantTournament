using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    public class UpdateTournamentStatusDTO
    {
        // Draft, Registration, Running or Finished.
        [Required, MaxLength(20)]
        public string Status { get; set; } = null!;
    }
}
