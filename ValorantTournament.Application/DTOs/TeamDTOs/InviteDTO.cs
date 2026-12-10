using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    // Either an Email or a RiotId, never both. An email invite works even when
    // nobody has signed up with that address yet; a Riot ID needs an account.
    public class CreateInviteDTO
    {
        [EmailAddress, MaxLength(256)]
        public string? Email { get; set; }

        [MaxLength(50)]
        public string? RiotId { get; set; }
    }

    public class InviteDTO
    {
        public int Id { get; set; }
        public int TeamId { get; set; }
        public string TeamName { get; set; } = null!;
        public string TeamTag { get; set; } = null!;
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = null!;
        public string? InvitedRiotId { get; set; }
        public string? InvitedEmail { get; set; }
        public string InvitedUserName { get; set; } = null!;
        public string Status { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime? RespondedAt { get; set; }
    }

    public class InviteResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public InviteDTO? Invite { get; set; }
    }

    public class InviteListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<InviteDTO> Invites { get; set; } = new();
    }
}
