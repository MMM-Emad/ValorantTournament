using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class TeamInvite
    {
        public int Id { get; set; }

        public int TeamId { get; set; }

        public Team Team { get; set; } = null!;

        // The invited player, when the captain invites an existing account by RiotId.
        public string? InvitedUserId { get; set; } = null!;

        // Snapshot of the RiotId as typed, so the invite survives a rename.
        [MaxLength(50)]
        public string InvitedRiotId { get; set; } = null!;

        [Required, MaxLength(64)]
        public string Token { get; set; } = null!;

        public InviteStatus Status { get; set; } = InviteStatus.Pending;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; }

        public DateTime? RespondedAt { get; set; }
    }
}
