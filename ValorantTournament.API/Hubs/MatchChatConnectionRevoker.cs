using Microsoft.AspNetCore.SignalR;
using ValorantTournament.Application.Interfaces;

namespace ValorantTournament.API.Hubs
{
    // The API-side implementation of IMatchChatConnectionRevoker: the
    // registry lives on the hub (this project), the callers are
    // Infrastructure services that only see the Application interface.
    // Singleton: it holds no state of its own, only the hub context.
    public sealed class MatchChatConnectionRevoker : IMatchChatConnectionRevoker
    {
        private readonly IHubContext<MatchChatHub> _hubContext;
        private readonly ILogger<MatchChatConnectionRevoker> _logger;

        public MatchChatConnectionRevoker(
            IHubContext<MatchChatHub> hubContext,
            ILogger<MatchChatConnectionRevoker> logger)
        {
            _hubContext = hubContext;
            _logger = logger;
        }

        public Task RevokeUserAsync(string userId, CancellationToken cancellationToken = default) =>
            MatchChatHub.RevokeUserAsync(_hubContext, _logger, userId);

        public Task RevokeMatchAsync(int matchId, string userId,
            CancellationToken cancellationToken = default) =>
            MatchChatHub.RevokeMatchAsync(_hubContext, _logger, matchId, userId);

        public Task RevokeUserFromMatchesAsync(string userId,
            IReadOnlyCollection<int> matchIds,
            CancellationToken cancellationToken = default) =>
            MatchChatHub.RevokeUserFromMatchesAsync(_hubContext, _logger, userId, matchIds);
    }

    // The hub registry's periodic recheck, hosted properly: this used
    // to be an unowned Task.Run loop started by the first join, which
    // shutdown could not cancel and nothing could observe. As a
    // BackgroundService the wait and an in-flight sweep both take the
    // stopping token. It runs from startup, not first join; with no
    // connections a sweep is a dictionary count check.
    public sealed class MatchChatRevocationSweepService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IHubContext<MatchChatHub> _hubContext;
        private readonly ILogger<MatchChatRevocationSweepService> _logger;

        public MatchChatRevocationSweepService(
            IServiceScopeFactory scopes,
            IHubContext<MatchChatHub> hubContext,
            ILogger<MatchChatRevocationSweepService> logger)
        {
            _scopes = scopes;
            _hubContext = hubContext;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                while (true)
                {
                    // Jitter so the sweep does not land on the same
                    // second as every other periodic job in the process.
                    var delay = MatchChatHub.RecheckInterval
                        + TimeSpan.FromSeconds(Random.Shared.Next(-5, 6));
                    await Task.Delay(delay, stoppingToken);
                    try
                    {
                        await MatchChatHub.SweepAsync(
                            _scopes, _hubContext, _logger, stoppingToken);
                    }
                    catch (OperationCanceledException)
                        when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // A transient failure (DB hiccup) must not kill
                        // the loop and leave every connection receiving
                        // forever with no revocation check. Nothing was
                        // evicted on a failed sweep; retry next tick.
                        _logger.LogWarning(ex,
                            "Match chat revocation sweep failed; retrying next interval.");
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal shutdown.
            }
        }
    }
}
