using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services
{
    // Veto start and map-pool edits used to serialise with Serializable
    // transactions. At round start that deadlocks unrelated matches
    // against each other: every StartAsync reads VetoSessions for a row
    // that does not exist yet, SQL Server takes a RangeS-S lock on the
    // same gap for all of them, and the inserts then collide trying to
    // upgrade (SQL 1205). An application lock splits the two sides
    // instead, same as TournamentRegistrationLockScope: starting a veto
    // takes it Shared, so any number of matches start in parallel,
    // while changing the pool (create / activate / deactivate a map)
    // takes it Exclusive and waits for in-flight starts to land before
    // it checks for a running veto. Redrawing a bracket also
    // takes it Exclusive (a first draw does not: no match exists for
    // a veto to start on yet): a redraw deletes every match and VetoSession
    // cascades from Match, so a start landing mid-redraw would have
    // its session silently cascade-deleted. Lock order where both
    // locks are held is always registration -> map-pool (the draw);
    // starts and pool edits take only this lock, so nothing inverts
    // it. Two captains starting the SAME
    // match still race to the unique index on VetoSessions.MatchId,
    // and the loser is handed the winner's session, as before.
    //
    // The lock is transaction-owned, so commit/rollback always releases
    // it. SQL Server only; on other providers (the SQLite test suite)
    // acquisition is a no-op and only the transaction wrapper remains.
    public sealed class MapPoolLockScope : IAsyncDisposable
    {
        private readonly IDbContextTransaction? _ownedTransaction;
        private bool _committed;

        private MapPoolLockScope(IDbContextTransaction? ownedTransaction, bool acquired)
        {
            _ownedTransaction = ownedTransaction;
            Acquired = acquired;
        }

        public bool Acquired { get; }

        public static async Task<MapPoolLockScope> BeginAsync(
            AppDbContext context, bool exclusive)
        {
            // Callers that already opened a transaction acquire inside it
            // and keep owning it.
            if (context.Database.CurrentTransaction is not null)
            {
                var acquired = await AcquireAsync(context, exclusive);
                return new MapPoolLockScope(null, acquired);
            }

            var transaction = await context.Database.BeginTransactionAsync();
            try
            {
                var acquired = await AcquireAsync(context, exclusive);
                return new MapPoolLockScope(transaction, acquired);
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }
        }

        private static async Task<bool> AcquireAsync(AppDbContext context, bool exclusive)
        {
            if (!context.Database.IsSqlServer())
                return true;

            var connection = context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction =
                context.Database.CurrentTransaction?.GetDbTransaction();
            // Shared waits only for a pool edit in progress; exclusive
            // waits for the veto starts already in flight to land.
            // Exclusive waits are capped at 15s: a freeze/draw that
            // cannot start in 15s is stuck behind real work, and the
            // caller gets the friendly busy answer instead of hanging.
            var timeoutMs = exclusive ? 15000 : 10000;
            command.CommandText =
                "DECLARE @result int; " +
                "EXEC @result = sp_getapplock @Resource = @resource, " +
                $"@LockMode = '{(exclusive ? "Exclusive" : "Shared")}', " +
                "@LockOwner = 'Transaction', " +
                $"@LockTimeout = {timeoutMs}; SELECT @result;";
            var resource = command.CreateParameter();
            resource.ParameterName = "@resource";
            resource.Value = "map-pool";
            command.Parameters.Add(resource);
            // The command must outlive the lock wait: with the 30s
            // SqlClient default, a 30s LockTimeout was cut by error
            // -2 (a 500) before SQL Server could return -1 (busy).
            command.CommandTimeout = timeoutMs / 1000 + 15;
            var result = await command.ExecuteScalarAsync();
            return result is int code && code >= 0;
        }

        // Commits the owned transaction (releasing the lock). A scope
        // that borrowed the caller's transaction leaves it alone.
        public async Task CommitAsync()
        {
            if (_ownedTransaction is null || _committed)
                return;
            // No cache bump here: AppDbContext's transaction interceptor
            // evicts the public-read cache at this commit, but only if a
            // save inside actually touched public data. A scope that
            // committed nothing (a refused registration, a veto start)
            // must not flush the cache the crowd is reading from.
            await _ownedTransaction.CommitAsync();
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            // Uncommitted owned transaction rolls back on dispose, which
            // also releases the lock.
            if (_ownedTransaction is not null)
                await _ownedTransaction.DisposeAsync();
        }
    }
}
