using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    public class CreateTeamDTO
    {
        [Required]
        public int TournamentId { get; set; }

        [Required, MaxLength(50)]
        public string Name { get; set; } = null!;

        [Required, MaxLength(10)]
        public string Tag { get; set; } = null!;
    }

    public class UpdateTeamDTO
    {
        [Required, MaxLength(50)]
        public string Name { get; set; } = null!;

        [Required, MaxLength(10)]
        public string Tag { get; set; } = null!;
    }
}
