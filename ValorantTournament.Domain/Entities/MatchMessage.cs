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

        public DateTime SentAt { get; set; } = DateTime.UtcNow;
    }
}
