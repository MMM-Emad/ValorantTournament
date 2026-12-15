using System.ComponentModel.DataAnnotations;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class VetoStep
    {
        public int Id { get; set; }

        public int VetoSessionId { get; set; }

        public VetoSession VetoSession { get; set; } = null!;

        public int StepNumber { get; set; }

        public int TeamId { get; set; }

        public Team Team { get; set; } = null!;

        public VetoAction Action { get; set; }

        // Null while the step is still waiting on that team.
        public int? MapId { get; set; }

        public Map Map { get; set; } = null!;

        [MaxLength(60)]
        public string? MapName { get; set; } = null!;

        public MapSide? Side { get; set; }
        public bool IsDeciderSide { get; set; }

        public DateTime? ActedAt { get; set; }

        // Set only when the admin acted for a captain who did not show up.
        public string? ActedByAdminId { get; set; }
    }
}
