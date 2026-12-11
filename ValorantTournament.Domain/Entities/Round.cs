using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace ValorantTournament.Domain.Entites
{
    public class Round
    {
        public int Id { get; set; }

        public int TournamentId { get; set; }

        public Tournament Tournament { get; set; } = null!;

        public int RoundNumber { get; set; }

        [Required, MaxLength(50)]
        public string Name { get; set; } = null!;

        // R16 and QF are BO1, SF and both finals are BO3, grand final is BO5.
        public int BestOf { get; set; } = 1;

        public bool IsLowerBracket { get; set; }

        // Default time for every match in this round. A single match can override it.
        public DateTime? ScheduledAt { get; set; }

        public List<Match> Matches { get; set; } = new List<Match>();
    }
}
