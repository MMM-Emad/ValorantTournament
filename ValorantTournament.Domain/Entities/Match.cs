using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class Match
    {
        public int Id { get; set; }

        public int TournamentId { get; set; }

        public Tournament Tournament { get; set; } = null!;

        public int RoundId { get; set; }

        public Round Round { get; set; } = null!;

        public int PositionInRound { get; set; }

        // Null on a bye.
        public int? TeamAId { get; set; }

        public Team? TeamA { get; set; } = null!;

        public int? TeamBId { get; set; }

        public Team? TeamB { get; set; } = null!;

        public int BestOf { get; set; } = 1;

        // Null until the admin schedules it; per-match override of the round default.
        public DateTime? ScheduledAt { get; set; }

        public MatchStatus Status { get; set; } = MatchStatus.Scheduled;

        public int? WinnerTeamId { get; set; }

        public Team? Winner { get; set; } = null!;

        public int? NextMatchId { get; set; }

        public Match? NextMatch { get; set; } = null!;

        // Loser drops here in a double-elimination bracket; null otherwise.
        public int? LoserNextMatchId { get; set; }

        public Match? LoserNextMatch { get; set; } = null!;

        // Admin enters the score; the result is final on confirm. No opponent confirmation.
        public string? ScoreEnteredByAdminId { get; set; } = null!;

        public DateTime? ConfirmedAt { get; set; }

        public List<MatchMap> Maps { get; set; } = new List<MatchMap>();

        public VetoSession? Veto { get; set; } = null!;

        public List<MatchRoom> Rooms { get; set; } = new List<MatchRoom>();

        // Two people changing this row at the same time used to mean the second one silently won.
        // SQL Server bumps this on every update and EF puts it in the WHERE clause, so the second
        // write fails with a conflict instead.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }
}
