using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services
{
    // Registration writes used to serialise against closing/drawing by
    // touching the tournament row, so every create/join/leave in a
    // tournament fought over one RowVersion: at registration open that
    // is a collision storm (most concurrent writers lose with a 409 and
    // retry into the same wall). An application lock splits the two
    // sides instead: player operations take it Shared and run fully in
    // parallel with each other, while the operations that freeze the
    // entry list (close registration, draw, publish, approve a
    // withdrawal, add a tournament admin) take it Exclusive and wait
    // for in-flight registrations to land before they read the roster.
    // Same-team roster races are still serialised by the team row's own
    // concurrency token, exactly as before.
    //
    // The lock is transaction-owned, so commit/rollback always releases
    // it. SQL Server only; on other providers (the SQLite test suite)
    // acquisition is a no-op and only the transaction wrapper remains.
    public sealed class TournamentRegistrationLockScope : IAsyncDisposable
    {
        private readonly IDbContextTransaction? _ownedTransaction;
        private bool _committed;

        private TournamentRegistrationLockScope(
            IDbContextTransaction? ownedTransaction, bool acquired)
        {
            _ownedTransaction = ownedTransaction;
            Acquired = acquired;
        }

        public bool Acquired { get; }

        public static async Task<TournamentRegistrationLockScope> BeginAsync(
            AppDbContext context, int tournamentId, bool exclusive)
        {
            // Callers that already opened a transaction (draw, publish,
            // withdrawal) acquire inside it and keep owning it.
            if (context.Database.CurrentTransaction is not null)
            {
                var acquired = await AcquireAsync(context, tournamentId, exclusive);
                return new TournamentRegistrationLockScope(null, acquired);
            }

            var transaction = await context.Database.BeginTransactionAsync();
            try
            {
                var acquired = await AcquireAsync(context, tournamentId, exclusive);
                return new TournamentRegistrationLockScope(transaction, acquired);
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }
        }

        private static async Task<bool> AcquireAsync(
            AppDbContext context, int tournamentId, bool exclusive)
        {
            if (!context.Database.IsSqlServer())
                return true;

            var connection = context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction =
                context.Database.CurrentTransaction?.GetDbTransaction();
            // Shared waits only for a freeze in progress; exclusive
            // waits for the registrations already in flight to land.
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
            resource.Value = $"tournament-reg:{tournamentId}";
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
