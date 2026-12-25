using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace ValorantTournament.Domain.Entites
{
    // Append-only trail of every score an admin entered, so a correction is visible.
    public class MatchResultLog
    {
        public int Id { get; set; }

        public int MatchId { get; set; }

        public Match Match { get; set; } = null!;

        public string EnteredByAdminId { get; set; } = null!;

        public int TeamAScore { get; set; }

        public int TeamBScore { get; set; }

        public int? WinnerTeamId { get; set; }

        [MaxLength(300)]
        public string? ScreenshotUrl { get; set; } = null!;

        // Set on rows that are not a series result: a removed map score, with
        // the score that was taken back, so the trail shows the correction.
        [MaxLength(300)]
        public string? Note { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
