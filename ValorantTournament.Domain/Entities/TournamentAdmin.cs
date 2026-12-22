namespace ValorantTournament.Domain.Entites
{
    // Who runs one tournament. A row here means this user manages this tournament:
    // they can edit it, run its bracket, set match times, enter and revert results,
    // approve a withdrawal and remove a team. The Admin role is still what makes a
    // main admin, and a main admin needs no row here.
    public class TournamentAdmin
    {
        // Composite key with UserId: the same person cannot be added twice to the
        // same tournament, and the database is what enforces it.
        public int TournamentId { get; set; }

        public string UserId { get; set; } = null!;

        // The main admin who granted it. Kept for the audit trail, never for the check.
        public string AddedByUserId { get; set; } = null!;

        public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    }
}