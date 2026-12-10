using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    public class UpdateTournamentDTO
    {
        [Required, MaxLength(80)]
        public string Name { get; set; } = null!;

        public bool HasLowerBracket { get; set; }

        public DateTime RegistrationOpenAt { get; set; }

        public DateTime RegistrationCloseAt { get; set; }
    }
}
