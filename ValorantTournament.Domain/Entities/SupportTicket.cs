using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    // One support conversation per player while it is open. Closed tickets
    // stay readable for 30 days, then the service purges them (with their
    // messages and screenshots) so the table never grows without bound.
    // A guest ticket (UserId null) is for someone who cannot sign in at
    // all: it is reached through a secret emailed link, capped in total,
    // and deleted outright the moment it closes.
    public class SupportTicket
    {
        public int Id { get; set; }

        public string? UserId { get; set; }

        // Guest tickets only: who to answer, and the hash of the secret
        // link token. The token itself is never stored, only emailed.
        [MaxLength(60)]
        public string? GuestName { get; set; }

        [MaxLength(256)]
        public string? GuestEmail { get; set; }

        [MaxLength(64)]
        public string? GuestTokenHash { get; set; }

        [Required, MaxLength(80)]
        public string Title { get; set; } = null!;

        public TicketCategory Category { get; set; } = TicketCategory.Other;

        // Optional link: a tournament admin only sees tickets linked to a
        // tournament they run, so this is also the scoping key.
        public int? TournamentId { get; set; }

        public TicketStatus Status { get; set; } = TicketStatus.Open;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;

        public DateTime? ClosedAt { get; set; }

        // Simple unread flags, flipped on reply and cleared on view. No
        // per-message read rows: one boolean per side is all the badge and
        // the list dot need.
        public bool UnreadForAdmin { get; set; }

        public bool UnreadForUser { get; set; }

        // Reply, close and delete all race each other on this row; the
        // token makes the loser fail (and retry or conflict) instead of
        // posting onto a closed ticket or double-counting the thread cap.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public List<SupportTicketMessage> Messages { get; set; } = new();
    }

    public class SupportTicketMessage
    {
        public int Id { get; set; }

        public int SupportTicketId { get; set; }

        public SupportTicket SupportTicket { get; set; } = null!;

        // Null when a guest wrote it; FromAdmin tells the sides apart.
        public string? SenderUserId { get; set; }

        // True when an admin wrote it; the owner is the only other writer,
        // so this is also how the client aligns the thread.
        public bool FromAdmin { get; set; }

        [MaxLength(2000)]
        public string? Body { get; set; }

        [MaxLength(300)]
        public string? ImageUrl { get; set; }

        // Cloudinary id, kept so the purge can delete the asset with the row
        // instead of leaking it.
        [MaxLength(200)]
        public string? ImagePublicId { get; set; }

        public DateTime SentAt { get; set; } = DateTime.UtcNow;
    }
}
