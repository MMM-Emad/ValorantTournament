using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services
{
    // One exclusive application lock per match for chat writes and chat
    // teardown, so the two cannot interleave:
    //
    // - Sending takes it only for the final count-check + insert (never
    //   across the Cloudinary upload), which makes the per-room message
    //   and screenshot caps exact instead of two parallel sends both
    //   passing the check at 499/29.
    // - Revert cleanup and tournament delete take it for every match
    //   whose rooms they are about to delete, before snapshotting the
    //   screenshot public ids, and hold it to commit. A send either
    //   lands before the snapshot (its asset is in the delete list) or
    //   waits, then finds its room gone and refuses, deleting the asset
    //   it just uploaded. Without this a message could slip between the
    //   snapshot and the cascade delete and orphan its screenshot.
    //
    // Lock order: tournament delete holds the registration lock first,
    // then these in ascending match id; revert holds its serializable
    // transaction, then these ascending. A send holds only this lock
    // and, inside it, reads only the room/message rows — never the
    // match row a revert may have locked — so no cycle forms.
    //
    // Transaction-owned, so commit/rollback always releases it. SQL
    // Server only; on other providers (the SQLite test suite)
    // acquisition is a no-op and only the transaction wrapper remains.
    public sealed class MatchChatLockScope : IAsyncDisposable
    {
        private readonly IDbContextTransaction? _ownedTransaction;
        private bool _committed;

        private MatchChatLockScope(IDbContextTransaction? ownedTransaction, bool acquired)
        {
            _ownedTransaction = ownedTransaction;
            Acquired = acquired;
        }

        public bool Acquired { get; }

        // timeoutMs: a send waits briefly for a teardown or a sibling
        // send; a teardown waits longer for sends already inserting.
        public static async Task<MatchChatLockScope> BeginAsync(
            AppDbContext context, IReadOnlyCollection<int> matchIds, int timeoutMs)
        {
            // Callers that already opened a transaction (revert,
            // tournament delete) acquire inside it and keep owning it;
            // the locks then release at their commit/rollback, after
            // which they delete the snapshotted assets.
            if (context.Database.CurrentTransaction is not null)
            {
                var acquired = await AcquireAsync(context, matchIds, timeoutMs);
                return new MatchChatLockScope(null, acquired);
            }

            var transaction = await context.Database.BeginTransactionAsync();
            try
            {
                var acquired = await AcquireAsync(context, matchIds, timeoutMs);
                return new MatchChatLockScope(transaction, acquired);
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }
        }

        private static async Task<bool> AcquireAsync(
            AppDbContext context, IReadOnlyCollection<int> matchIds, int timeoutMs)
        {
            if (!context.Database.IsSqlServer())
                return true;

            // Ascending, deduplicated: two teardowns overlapping on
            // several matches take them in the same order and cannot
            // deadlock each other.
            foreach (var matchId in matchIds.Distinct().OrderBy(id => id))
            {
                var connection = context.Database.GetDbConnection();
                await using var command = connection.CreateCommand();
                command.Transaction =
                    context.Database.CurrentTransaction?.GetDbTransaction();
                command.CommandText =
                    "DECLARE @result int; " +
                    "EXEC @result = sp_getapplock @Resource = @resource, " +
                    "@LockMode = 'Exclusive', " +
                    "@LockOwner = 'Transaction', " +
                    $"@LockTimeout = {timeoutMs}; SELECT @result;";
                var resource = command.CreateParameter();
                resource.ParameterName = "@resource";
                resource.Value = $"match-chat:{matchId}";
                command.Parameters.Add(resource);
                var result = await command.ExecuteScalarAsync();
                if (result is not int code || code < 0)
                    return false;
            }

            return true;
        }

        // Commits the owned transaction (releasing the lock). A scope
        // that borrowed the caller's transaction leaves it alone.
        public async Task CommitAsync()
        {
            if (_ownedTransaction is null || _committed)
                return;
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

    // Deleting chat screenshots from Cloudinary once their rows are
    // gone. Shared by revert cleanup and tournament delete.
    public static class MatchChatAssets
    {
        // Rows first, assets after commit: deleting assets first would
        // leave live messages with broken screenshots if the SQL delete
        // then rolled back, while the reverse only risks orphaned
        // assets — bounded, and the failed ids are logged for manual
        // cleanup. Legacy messages have a null public id (the column
        // did not exist when they were sent); those assets leak, which
        // OPS.md notes. Callers pass only non-null ids.
        public static async Task DeleteQuietlyAsync(
            ISaveFileService? files, ILogger logger, IReadOnlyCollection<string> publicIds)
        {
            if (publicIds.Count == 0)
                return;

            if (files is null)
            {
                logger.LogWarning(
                    "No file service configured; chat screenshots not deleted from Cloudinary: {PublicIds}",
                    string.Join(", ", publicIds));
                return;
            }

            try
            {
                var failed = await files.DeleteFilesAsync(publicIds, "image");
                if (failed.Count > 0)
                    logger.LogWarning(
                        "Chat screenshots not deleted from Cloudinary: {PublicIds}",
                        string.Join(", ", failed));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Could not bulk-delete chat screenshots: {PublicIds}",
                    string.Join(", ", publicIds));
            }
        }
    }
}
