using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using ValorantTournament.Domain.Enums;

namespace ValorantTournament.Domain.Entites
{
    public class Tournament
    {
        public int Id { get; set; }

        [Required, MaxLength(80)]
        public string Name { get; set; } = null!;

        [Required, MaxLength(80)]
        public string Slug { get; set; } = null!;

        public bool HasLowerBracket { get; set; }

        public DateTime RegistrationOpenAt { get; set; }

        public DateTime RegistrationCloseAt { get; set; }

        public TournamentStatus Status { get; set; } = TournamentStatus.Draft;

        public DateTime? BracketGeneratedAt { get; set; }

        // Null until the admin publishes the draw. Players see nothing before that.
        public DateTime? BracketPublishedAt { get; set; }

        // The banner the admin uploads. Shown on the tournament card and the detail header.
        [MaxLength(300)]
        public string? BannerUrl { get; set; }

        // Cloudinary id of the banner, so replacing or deleting the
        // tournament can remove the old asset instead of leaking it.
        [MaxLength(200)]
        public string? BannerPublicId { get; set; }

        // This tournament's own rules, plain text. Editable by its admins until
        // registration closes; after that the text players signed up under is fixed.
        [MaxLength(10000)]
        public string? Rules { get; set; }

        // Invite link to this tournament's Discord server, shown to every visitor.
        // Stored only in the canonical https://discord.gg/<code> form the service
        // normalises to, and editable at any time: a dead invite has to be
        // replaceable mid-tournament, unlike the rules.
        [MaxLength(200)]
        public string? DiscordInviteUrl { get; set; }

        public string CreatedByUserId { get; set; } = null!;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Draw, publish, status changes and delete all race each other on
        // this row; the token makes the loser fail with a conflict instead
        // of redrawing a published bracket or deleting a live tournament.
        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public List<Team> Teams { get; set; } = new List<Team>();

        public List<Round> Rounds { get; set; } = new List<Round>();

        public List<Match> Matches { get; set; } = new List<Match>();
    }

}
