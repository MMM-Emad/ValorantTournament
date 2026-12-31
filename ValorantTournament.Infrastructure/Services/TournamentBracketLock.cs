using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services
{
    // Decisive bracket writes serialise on one exclusive application
    // lock per tournament. Two admins closing the last two matches at
    // the same moment each resolved the bracket from a snapshot taken
    // before the other's commit (Azure SQL runs READ COMMITTED
    // SNAPSHOT by default): both saw the other match still open, so
    // neither finished the tournament and it stayed Running forever —
    // the same shape left a bye Scheduled when two feeders decided
    // together. Without RCSI the pair deadlocked instead (AB-BA on
    // the downstream rows). Holding this lock from the first read to
    // commit makes the second writer resolve from the first's
    // committed state.
    //
    // Lock order everywhere is fixed: registration -> bracket ->
    // map-pool -> match-chat. Result entry/forfeit/revert take only
    // this lock (revert then chat); withdrawal, draw, publish and
    // tournament delete take registration first, then this.
    //
    // Transaction-owned, released by commit/rollback. SQL Server
    // only; on other providers (the SQLite test suite) acquisition
    // is a no-op and only the transaction wrapper remains.
    public sealed class TournamentBracketLockScope : IAsyncDisposable
    {
        private readonly IDbContextTransaction? _ownedTransaction;
        private bool _committed;

        private TournamentBracketLockScope(
            IDbContextTransaction? ownedTransaction, bool acquired)
        {
            _ownedTransaction = ownedTransaction;
            Acquired = acquired;
        }

        public bool Acquired { get; }

        public static async Task<TournamentBracketLockScope> BeginAsync(
            AppDbContext context, int tournamentId)
        {
            if (context.Database.CurrentTransaction is not null)
            {
                var acquired = await AcquireAsync(context, tournamentId);
                return new TournamentBracketLockScope(null, acquired);
            }

            var transaction = await context.Database.BeginTransactionAsync();
            try
            {
                var acquired = await AcquireAsync(context, tournamentId);
                return new TournamentBracketLockScope(transaction, acquired);
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }
        }

        private static async Task<bool> AcquireAsync(
            AppDbContext context, int tournamentId)
        {
            if (!context.Database.IsSqlServer())
                return true;

            var connection = context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction =
                context.Database.CurrentTransaction?.GetDbTransaction();
            // A decisive write is short; 15s behind another one means
            // something is stuck, and busy beats hanging. The command
            // timeout must outlive the lock wait or SqlClient cuts it
            // with error -2 (a 500) before SQL returns -1 (busy).
            const int timeoutMs = 15000;
            command.CommandTimeout = timeoutMs / 1000 + 15;
            command.CommandText =
                "DECLARE @result int; " +
                "EXEC @result = sp_getapplock @Resource = @resource, " +
                "@LockMode = 'Exclusive', " +
                "@LockOwner = 'Transaction', " +
                $"@LockTimeout = {timeoutMs}; SELECT @result;";
            var resource = command.CreateParameter();
            resource.ParameterName = "@resource";
            resource.Value = $"tournament-bracket:{tournamentId}";
            command.Parameters.Add(resource);
            var result = await command.ExecuteScalarAsync();
            return result is int code && code >= 0;
        }

        public async Task CommitAsync()
        {
            if (_ownedTransaction is null || _committed)
                return;
            await _ownedTransaction.CommitAsync();
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (_ownedTransaction is not null)
                await _ownedTransaction.DisposeAsync();
        }
    }
}
