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

        // Null leaves the rules untouched, so an older client editing the dates does
        // not wipe them. Clearing goes through the dedicated rules endpoint.
        [MaxLength(10000)]
        public string? Rules { get; set; }
    }

    public class UpdateTournamentRulesDTO
    {
        // Empty clears the rules. Plain text only; the page renders it as text.
        [MaxLength(10000)]
        public string? Rules { get; set; }
    }
}
