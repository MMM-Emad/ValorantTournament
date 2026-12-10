using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    public class CreateTournamentDTO
    {
        [Required, MaxLength(80)]
        public string Name { get; set; } = null!;

        // Optional: derived from the name when left empty.
        [MaxLength(80)]
        public string? Slug { get; set; }

        public bool HasLowerBracket { get; set; }

        public DateTime RegistrationOpenAt { get; set; }

        public DateTime RegistrationCloseAt { get; set; }
    }
}
