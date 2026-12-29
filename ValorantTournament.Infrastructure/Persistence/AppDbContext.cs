using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Infrastructure.Services;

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

        // Public-read cache invalidation (see PublicReadCache): a save
        // that touches tournament-shaped data bumps the cache version so
        // the next public read reloads. Identity writes — refresh-token
        // rotation on every login and refresh — must not, or the cache
        // would flush exactly when the crowd arrives. AppUser is absent
        // for the same reason: a renamed player's old UserName can show
        // in the cached public team list for up to the 15s TTL. That is
        // accepted; bumping on identity writes would flush constantly.
        private bool TouchesPublicData() => ChangeTracker.Entries().Any(e =>
            e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            && e.Entity is Tournament or Team or TeamMember or TeamInvite
                or Round or Match or MatchMap or MatchResultLog or Map
                or TournamentAdmin);

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            var bump = TouchesPublicData();
            var result = base.SaveChanges(acceptAllChangesOnSuccess);
            if (bump) PublicReadCache.Bump();
            return result;
        }

        public override async Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var bump = TouchesPublicData();
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (bump) PublicReadCache.Bump();
            return result;
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        }
    }

}
