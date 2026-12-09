namespace ValorantTournament.Domain.Entites
{
    // Per-match chat. Captains upload the result screenshot here; the admin types the score.
    public class MatchRoom
    {
        public int Id { get; set; }

        public int MatchId { get; set; }

        public Match Match { get; set; } = null!;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<MatchMessage> Messages { get; set; } = new List<MatchMessage>();
    }
}
