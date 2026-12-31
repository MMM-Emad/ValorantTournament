using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class MatchMessage
    {
        public int Id { get; set; }

        public int MatchRoomId { get; set; }

        public MatchRoom MatchRoom { get; set; } = null!;

        public string SenderUserId { get; set; } = null!;

        public MessageType Type { get; set; } = MessageType.Text;

        [MaxLength(2000)]
        public string? Body { get; set; } = null!;

        [MaxLength(300)]
        public string? ImageUrl { get; set; } = null!;

        // Cloudinary id of the screenshot, kept so deleting the room
        // (revert cleanup, tournament delete) deletes the asset with the
        // row instead of leaking it. Rows written before this column
        // existed have null here: their assets cannot be deleted by id
        // and leak on cleanup (see OPS.md).
        [MaxLength(200)]
        public string? ImagePublicId { get; set; }

        public DateTime SentAt { get; set; } = DateTime.UtcNow;
    }
}
