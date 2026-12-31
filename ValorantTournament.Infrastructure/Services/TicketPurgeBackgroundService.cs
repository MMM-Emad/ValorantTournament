using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;

namespace ValorantTournament.Infrastructure.Services
{
    // Hourly retention purge for support tickets: closed tickets past
    // 30 days and guest tickets idle past 14 days, one small batch per
    // run, screenshots bulk-deleted with the rows. This used to ride
    // along inside ticket requests, where a batch of asset deletes
    // could hold a player's response open until the proxy timed out.
    // One timer, one scoped service per run, nothing else — the load
    // is a single indexed query an hour. Single instance, like the
    // in-memory budgets: two instances would just split the batch
    // work, each delete is idempotent.
    public class TicketPurgeBackgroundService : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
        private static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(1);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<TicketPurgeBackgroundService> _logger;

        public TicketPurgeBackgroundService(IServiceScopeFactory scopeFactory,
            ILogger<TicketPurgeBackgroundService> logger)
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
                        var tickets = scope.ServiceProvider
                            .GetRequiredService<ISupportTicketService>();
                        await tickets.PurgeExpiredAsync(stoppingToken);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        // A failed purge retries next hour; it must never
                        // take the host down with it.
                        _logger.LogError(ex, "Support ticket purge failed; retrying next hour.");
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
