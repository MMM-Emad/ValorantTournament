using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Domain.Entites;

namespace ValorantTournament.Infrastructure.Persistence
{
    public class AppDbContext : IdentityDbContext<AppUser>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Map> Maps { get; set; }
        public DbSet<Tournament> Tournaments { get; set; }
        public DbSet<Team> Teams { get; set; }
        public DbSet<TeamMember> TeamMembers { get; set; }
        public DbSet<TeamInvite> TeamInvites { get; set; }
        public DbSet<Round> Rounds { get; set; }
        public DbSet<Match> Matches { get; set; }
        public DbSet<MatchMap> MatchMaps { get; set; }
        public DbSet<VetoSession> VetoSessions { get; set; }
        public DbSet<VetoStep> VetoSteps { get; set; }
        public DbSet<MatchRoom> MatchRooms { get; set; }
        public DbSet<MatchMessage> MatchMessages { get; set; }
        public DbSet<MatchResultLog> MatchResultLogs { get; set; }
        public DbSet<Feedback> Feedbacks { get; set; }
        public DbSet<TournamentAdmin> TournamentAdmins { get; set; }
        public DbSet<UserProfileChangeLog> UserProfileChangeLogs { get; set; }
        public DbSet<SupportTicket> SupportTickets { get; set; }
        public DbSet<SupportTicketMessage> SupportTicketMessages { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        }
    }

}
