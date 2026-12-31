using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;

namespace ValorantTournament.Infrastructure.Services
{
    // Periodic retention cleanup for match-chat screenshots: finished
    // tournaments past ChatImages:RetentionDays (default 30) have
    // their screenshots bulk-deleted from Cloudinary, a few bounded
    // batches per run. Six-hourly, like the ticket purge hourly: the
    // eligibility query has no SentAt-leading index to seek, so it
    // scans the message table — cheap at this scale a few times a
    // day, and the batch bound caps the Cloudinary calls per run.
    // Single instance, like the other in-memory budgets: two
    // instances would split the batches, and every delete is
    // idempotent (not_found counts as gone).
    public class ChatImageCleanupBackgroundService : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
        private static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(2);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<ChatImageCleanupBackgroundService> _logger;

        public ChatImageCleanupBackgroundService(IServiceScopeFactory scopeFactory,
            ILogger<ChatImageCleanupBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(FirstRunDelay, stoppingToken);
                using var timer = new PeriodicTimer(Interval);
                do
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var chat = scope.ServiceProvider
                            .GetRequiredService<IMatchChatService>();
                        await chat.PurgeExpiredChatImagesAsync(stoppingToken);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        // A failed cleanup retries next run; it must
                        // never take the host down with it.
                        _logger.LogError(ex,
                            "Chat image cleanup failed; retrying next run.");
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal shutdown.
            }
        }
    }
}
