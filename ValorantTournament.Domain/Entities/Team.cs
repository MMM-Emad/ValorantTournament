using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class Team
    {
        public int Id { get; set; }

        public int TournamentId { get; set; }

        public Tournament Tournament { get; set; } = null!;

        [Required, MaxLength(50)]
        public string Name { get; set; } = null!;

        [Required, MaxLength(10)]
        public string Tag { get; set; } = null!;

        public string CaptainUserId { get; set; } = null!;

        public TeamStatus Status { get; set; } = TeamStatus.Incomplete;

        // Set only when an admin approves a whole-team withdrawal.
        public string? WithdrawalApprovedByUserId { get; set; } = null!;

        public DateTime? WithdrawalRequestedAt { get; set; }

        // Random draw slot; null until the bracket is generated.
        public int? DrawPosition { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<TeamMember> Members { get; set; } = new List<TeamMember>();

        public List<TeamInvite> Invites { get; set; } = new List<TeamInvite>();
    }

}
