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

        public string CaptainUserId { get; set; } = null!;

        // The code the captain shares so a player can join without an email invite.
        // Eight characters, unique across every team, and null on teams created
        // before join codes existed: those get one the first time it is read.
        [MaxLength(8)]
        public string? JoinCode { get; set; }

        public TeamStatus Status { get; set; } = TeamStatus.Incomplete;

        // Set only when an admin approves a whole-team withdrawal.
        public string? WithdrawalApprovedByUserId { get; set; } = null!;

        public DateTime? WithdrawalRequestedAt { get; set; }

        // Random draw slot; null until the bracket is generated.
        public int? DrawPosition { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Two people changing this row at the same time used to mean the second one silently won.
        // SQL Server bumps this on every update and EF puts it in the WHERE clause, so the second
        // write fails with a conflict instead.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public List<TeamMember> Members { get; set; } = new List<TeamMember>();

        public List<TeamInvite> Invites { get; set; } = new List<TeamInvite>();
    }

}
