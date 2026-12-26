using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    // Riot ID only: the invited player must already have an account. Players
    // without one join with the team's join code instead.
    public class CreateInviteDTO
    {
        [MaxLength(50)]
        public string? RiotId { get; set; }
    }

    public class InviteDTO
    {
        public int Id { get; set; }
        public int TeamId { get; set; }
        public string TeamName { get; set; } = null!;
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = null!;
        public string? InvitedRiotId { get; set; }
        public string? InvitedEmail { get; set; }
        public string InvitedUserName { get; set; } = null!;
        // Who sent it, so the invites page does not fetch every inviting
        // team just to name its captain.
        public string? CaptainUserName { get; set; }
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

        // Pending invites out of teams this player captains, so the invites
        // page needs no team list of its own to find them.
        public List<InviteDTO> SentInvites { get; set; } = new();
    }
}
