using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    // One session per match. No timers: if a captain disappears the admin advances it.
    public class VetoSession
    {
        public int Id { get; set; }

        public int MatchId { get; set; }

        public Match Match { get; set; } = null!;

        // Whoever did not start the veto picks side on the leftover map.
        public int FirstPickTeamId { get; set; }

        public Team FirstPickTeam { get; set; } = null!;

        public int CurrentStepNumber { get; set; } = 1;

        public VetoState State { get; set; } = VetoState.Pending;

        public DateTime StartedAt { get; set; }

        public DateTime? CompletedAt { get; set; }

        public List<VetoStep> Steps { get; set; } = new List<VetoStep>();

        // Every step action writes this row, so one token covers the whole veto: two actors on the
        // same step cannot both pass the step-number check and have the later one silently replace
        // the earlier ban or pick.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }
}
