using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    public class CreateTeamDTO
    {
        [Required]
        public int TournamentId { get; set; }

        [Required, MaxLength(50)]
        public string Name { get; set; } = null!;

    }

    public class UpdateTeamDTO
    {
        [Required, MaxLength(50)]
        public string Name { get; set; } = null!;

    }

    // The code a player types on My team. Spaces and dashes are stripped and case
    // is ignored, because a code gets read out loud and typed by hand.
    public class TransferCaptainDTO
    {
        [Required, MaxLength(450)]
        public string NewCaptainUserId { get; set; } = null!;
    }

    public class JoinTeamByCodeDTO
    {
        [Required, MaxLength(20)]
        public string Code { get; set; } = null!;
    }
}
