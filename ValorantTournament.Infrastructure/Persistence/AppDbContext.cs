using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
        // that touches tournament-shaped data evicts the cache so the
        // next public read reloads. Identity writes — refresh-token
        // rotation on every login and refresh — must not, or the cache
        // would flush exactly when the crowd arrives. AppUser is absent
        // for the same reason: a renamed player's old UserName can show
        // in the cached public team list for up to the 15s TTL. That is
        // accepted; bumping on identity writes would flush constantly.
        // VetoSession/VetoStep and chat rows are absent too: starting a
        // veto or sending a message changes nothing a public read shows.
        private bool TouchesPublicData() => ChangeTracker.Entries().Any(e =>
            e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            && e.Entity is Tournament or Team or TeamMember or TeamInvite
                or Round or Match or MatchMap or MatchResultLog or Map
                or TournamentAdmin);

        // Set when a save (or a set-based write, via MarkPublicDataDirty)
        // changed public data inside an explicit transaction. The bump
        // must wait for the commit: bumping at save time evicted the
        // cache while the writes were still invisible, a reader in
        // between re-cached pre-commit state, and nothing evicted it
        // again after the commit — the stale copy lived out its TTL.
        // The transaction interceptor below flushes this on commit and
        // drops it on rollback, whoever owns the transaction (a lock
        // scope, a service's own BeginTransaction, a borrowed outer
        // transaction), so no call site has to remember a post-commit
        // bump — and a scope that committed without saving anything
        // (a refused registration, a veto start) evicts nothing.
        private bool _pendingPublicBump;

        // For set-based writes (ExecuteUpdate/Delete) that bypass
        // SaveChanges: call after the statement succeeds. Inside an
        // explicit transaction the bump is deferred to its commit,
        // exactly like a save; outside one the statement already
        // committed on its own, so bump now.
        public void MarkPublicDataDirty()
        {
            if (Database.CurrentTransaction is not null)
                _pendingPublicBump = true;
            else
                PublicReadCache.Bump();
        }

        private void FlushPendingPublicBump()
        {
            if (!_pendingPublicBump)
                return;
            _pendingPublicBump = false;
            PublicReadCache.Bump();
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            var touches = TouchesPublicData();
            var inTransaction = Database.CurrentTransaction is not null;
            if (touches && inTransaction)
                _pendingPublicBump = true;
            try
            {
                var result = base.SaveChanges(acceptAllChangesOnSuccess);
                // No explicit transaction: the save's own implicit
                // transaction has committed by now, so evict now. Inside
                // one, the interceptor flushes at commit.
                if (touches && !inTransaction)
                    PublicReadCache.Bump();
                return result;
            }
            catch
            {
                // A failed save outside a transaction committed nothing.
                // Inside one the flag stays: the caller may recover and
                // commit other public writes, and a spare eviction is
                // harmless next to a missed one. Rollback drops it.
                if (!inTransaction)
                    _pendingPublicBump = false;
                throw;
            }
        }

        public override async Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var touches = TouchesPublicData();
            var inTransaction = Database.CurrentTransaction is not null;
            if (touches && inTransaction)
                _pendingPublicBump = true;
            try
            {
                var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
                if (touches && !inTransaction)
                    PublicReadCache.Bump();
                return result;
            }
            catch
            {
                if (!inTransaction)
                    _pendingPublicBump = false;
                throw;
            }
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            base.OnConfiguring(optionsBuilder);
            // Registered here, not in DI, so every context — production,
            // tests, design-time — flushes the pending bump the same way.
            // One shared instance: a fresh interceptor per context would
            // make every context's options unequal and defeat EF's
            // internal service-provider cache.
            optionsBuilder.AddInterceptors(PublicBumpTransactionInterceptor.Instance);
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        }

        // Flushes the pending public-cache bump when the transaction
        // that contains the writes actually commits, and drops it on
        // rollback. Savepoints are not used anywhere in the codebase;
        // if one ever is, a savepoint rollback would need the same
        // treatment for writes made after it.
        private sealed class PublicBumpTransactionInterceptor : DbTransactionInterceptor
        {
            public static readonly PublicBumpTransactionInterceptor Instance = new();

            public override void TransactionCommitted(
                System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData) =>
                (eventData.Context as AppDbContext)?.FlushPendingPublicBump();

            public override Task TransactionCommittedAsync(
                System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                (eventData.Context as AppDbContext)?.FlushPendingPublicBump();
                return Task.CompletedTask;
            }

            public override void TransactionRolledBack(
                System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData)
            {
                if (eventData.Context is AppDbContext context)
                    context._pendingPublicBump = false;
            }

            public override Task TransactionRolledBackAsync(
                System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                if (eventData.Context is AppDbContext context)
                    context._pendingPublicBump = false;
                return Task.CompletedTask;
            }
        }
    }
}
