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
        // Empty on an email invite to someone who has no account yet.
        [MaxLength(50)]
        public string? InvitedRiotId { get; set; }

        // The address the invite was sent to. Kept after signup so a pending invite
        // can be matched to the account that was created with that address.
        [MaxLength(256)]
        public string? InvitedEmail { get; set; }

        [Required, MaxLength(64)]
        public string Token { get; set; } = null!;

        public InviteStatus Status { get; set; } = InviteStatus.Pending;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; }

        public DateTime? RespondedAt { get; set; }

        // Accept racing cancel: without a token the second write silently
        // won and a cancelled invite could still be accepted.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }

}
