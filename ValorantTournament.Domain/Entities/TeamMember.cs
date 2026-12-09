using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    // TournamentId is denormalised on purpose: it is what makes
    // "one player can be on only one team per tournament" a unique index
    // instead of an application check that breaks under two simultaneous joins.
    public class TeamMember
    {
        public int Id { get; set; }

        public int TeamId { get; set; }

        public Team Team { get; set; } = null!;

        public int TournamentId { get; set; }

        public string UserId { get; set; } = null!;

        public TeamMemberRole Role { get; set; } = TeamMemberRole.Player;

        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    }
}
