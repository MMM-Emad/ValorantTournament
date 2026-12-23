using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Domain.Entites
{
    // Append-only trail of every change a player makes to their own account data,
    // one row per field, so an identity dispute (a Riot ID swapped after a match)
    // can be settled from the record instead of from memory. A password change is
    // logged as an event with no values: the log must never hold a password.
    public class UserProfileChangeLog
    {
        public int Id { get; set; }

        public string UserId { get; set; } = null!;

        [MaxLength(50)]
        public string Field { get; set; } = null!;

        [MaxLength(256)]
        public string? OldValue { get; set; }

        [MaxLength(256)]
        public string? NewValue { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
