namespace ValorantTournament.Domain.Entites
{
    // Per-match chat. Captains upload the result screenshot here; the admin types the score.
    // One match has up to three rooms: the shared room both captains and the
    // admin talk in (TeamId null), and one private room per team where only
    // that team's captain and the admin talk — disputes and delay requests
    // should not have to happen in front of the opponent.
    public class MatchRoom
    {
        public int Id { get; set; }

        public int MatchId { get; set; }

        public Match Match { get; set; } = null!;

        // Null for the shared room; otherwise the team whose private
        // admin chat this is.
        public int? TeamId { get; set; }

        public Team? Team { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<MatchMessage> Messages { get; set; } = new List<MatchMessage>();
    }
}
