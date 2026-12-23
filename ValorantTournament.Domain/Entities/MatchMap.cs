using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class MatchMap
    {
        public int Id { get; set; }

        public int MatchId { get; set; }

        public Match Match { get; set; } = null!;

        // 1..BestOf, in play order.
        public int MapNumber { get; set; }

        public int MapId { get; set; }

        public Map Map { get; set; } = null!;

        // Snapshot: renaming a map later must not rewrite finished matches.
        [Required, MaxLength(60)]
        public string MapName { get; set; } = null!;

        // Side choice: the team that lost the pick chooses side on this map.
        public int? SidePickedByTeamId { get; set; }

        public MapSide? PickedSide { get; set; }

        public Team SidePickedByTeam { get; set; } = null!;

        public int? WinnerTeamId { get; set; }

        public Team Winner { get; set; } = null!;

        // Admin-entered map score. Null until the map result is approved.
        public int? TeamAScore { get; set; }

        public int? TeamBScore { get; set; }

        public string? ResultEnteredByAdminId { get; set; }

        public DateTime? ResultEnteredAt { get; set; }

        // Two people changing this row at the same time used to mean the second one silently won.
        // SQL Server bumps this on every update and EF puts it in the WHERE clause, so the second
        // write fails with a conflict instead.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }
}
