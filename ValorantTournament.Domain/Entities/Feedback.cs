using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Domain.Entites
{
    // Everything sent from the contact page: feedback from players and requests to
    // host a tournament. Rows are only ever inserted and read, never edited.
    public class Feedback
    {
        public int Id { get; set; }

        [MaxLength(60)]
        public string? Name { get; set; }

        [MaxLength(120)]
        public string? Email { get; set; }

        [Required, MaxLength(2000)]
        public string Message { get; set; } = null!;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(45)]
        public string? IpAddress { get; set; }

        public string? UserId { get; set; }
    }
}
