using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.API.Hubs
{
    // Read-only live feed for a match room. Messages are posted through the controller so the
    // screenshot upload and the checks live in one place; the hub only pushes them out.
    [Authorize]
    public class MatchChatHub : Hub
    {
        private readonly IMatchChatService _chat;
        private readonly ITournamentAdminService _tournamentAdmins;
        private readonly IServiceScopeFactory _scopes;
        private readonly IHubContext<MatchChatHub> _hubContext;

        // Joining is not a lifetime pass. A connection that stays open while its
        // owner loses the room — tournament admin removed, a revert taking their
        // team out of the match, a password change after a compromise — would
        // otherwise keep receiving chat (lobby party codes included) and veto
        // updates until they closed the tab, long past the access token's expiry.
        // Every joined connection is re-checked on a timer and dropped the moment
        // it no longer belongs, and at token expiry so the client reconnects
        // with a refreshed token instead of riding the old one forever.
        private static readonly ConcurrentDictionary<string, CancellationTokenSource> Watchers = new();
        private static readonly TimeSpan RecheckInterval = TimeSpan.FromSeconds(30);

        public MatchChatHub(
            IMatchChatService chat,
            ITournamentAdminService tournamentAdmins,
            IServiceScopeFactory scopes,
            IHubContext<MatchChatHub> hubContext)
        {
            _chat = chat;
            _tournamentAdmins = tournamentAdmins;
            _scopes = scopes;
            _hubContext = hubContext;
        }

        public static string GroupName(int matchId) => $"match-{matchId}";

        public async Task<bool> JoinMatch(int matchId)
        {
            var userId = CurrentUserId(Context.User);

            if (userId is null || TokenExpired(Context.User))
                return false;

            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, userId);

            if (!await _chat.CanAccessAsync(matchId, userId, canManage))
                return false;

            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(matchId));
            StartWatcher(matchId, userId);
            return true;
        }

        public Task LeaveMatch(int matchId)
        {
            StopWatcher(Context.ConnectionId, matchId);
            return Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(matchId));
        }

        public override Task OnDisconnectedAsync(Exception? exception)
        {
            foreach (var key in Watchers.Keys.Where(k => k.StartsWith(Context.ConnectionId + ":", StringComparison.Ordinal)))
            {
                if (Watchers.TryRemove(key, out var watcher))
                {
                    watcher.Cancel();
                    watcher.Dispose();
                }
            }

            return base.OnDisconnectedAsync(exception);
        }

        private void StartWatcher(int matchId, string userId)
        {
            var key = $"{Context.ConnectionId}:{matchId}";
            var watcher = new CancellationTokenSource();
            if (!Watchers.TryAdd(key, watcher))
            {
                watcher.Dispose();
                return;
            }

            var connectionId = Context.ConnectionId;
            var caller = Context;
            var claims = Context.User;
            var token = watcher.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        await Task.Delay(RecheckInterval, token);

                        bool allowed;
                        try
                        {
                            allowed = !TokenExpired(claims)
                                && await StillAllowedAsync(matchId, userId, claims);
                        }
                        catch (Exception) when (!token.IsCancellationRequested)
                        {
                            // A transient failure (DB hiccup) must not kill
                            // the watcher and leave this connection receiving
                            // forever with no revocation check. Retry next tick.
                            continue;
                        }

                        if (!allowed)
                        {
                            await _hubContext.Groups.RemoveFromGroupAsync(connectionId, GroupName(matchId));
                            caller.Abort();
                            return;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // The connection went away or left the room on its own.
                }
                finally
                {
                    // Only remove our own entry: a leave+rejoin may have
                    // registered a newer watcher under the same key.
                    ((ICollection<KeyValuePair<string, CancellationTokenSource>>)Watchers)
                        .Remove(new KeyValuePair<string, CancellationTokenSource>(key, watcher));
                }
            }, token);
        }

        private static void StopWatcher(string connectionId, int matchId)
        {
            if (Watchers.TryRemove($"{connectionId}:{matchId}", out var watcher))
            {
                watcher.Cancel();
                watcher.Dispose();
            }
        }

        private async Task<bool> StillAllowedAsync(int matchId, string userId, ClaimsPrincipal? claims)
        {
            using var scope = _scopes.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(userId);
            if (user is null)
                return false;

            // A password change or reset rotates the security stamp. The token
            // this connection arrived with carries the stamp it was minted
            // under, so a session the owner meant to kill is recognised here
            // even though its access token has not expired yet. Tokens minted
            // before the claim existed simply skip this check.
            var stamp = claims?.FindFirstValue("sst");
            if (stamp is not null && !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal))
                return false;

            var admins = scope.ServiceProvider.GetRequiredService<ITournamentAdminService>();
            var chat = scope.ServiceProvider.GetRequiredService<IMatchChatService>();
            var canManage = await admins.CanManageMatchAsync(matchId, userId);
            return await chat.CanAccessAsync(matchId, userId, canManage);
        }

        private static bool TokenExpired(ClaimsPrincipal? user)
        {
            var exp = user?.FindFirstValue("exp");
            return exp is not null
                && long.TryParse(exp, out var seconds)
                && DateTimeOffset.FromUnixTimeSeconds(seconds) <= DateTimeOffset.UtcNow;
        }

        private static string? CurrentUserId(ClaimsPrincipal? user) =>
            user?.FindFirstValue("uid")
            ?? user?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user?.FindFirstValue("sub")
            ?? user?.FindFirstValue("nameid");
    }
}
