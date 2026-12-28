using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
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
        private readonly ILogger<MatchChatHub> _logger;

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
            IHubContext<MatchChatHub> hubContext,
            ILogger<MatchChatHub> logger)
        {
            _chat = chat;
            _tournamentAdmins = tournamentAdmins;
            _scopes = scopes;
            _hubContext = hubContext;
            _logger = logger;
        }

        // The shared room (and veto updates) ride the match group; each
        // private admin chat has its own group, joined only after the
        // same captain/admin check the REST endpoints run.
        public static string GroupName(int matchId, int? teamId = null) =>
            teamId is null ? $"match-{matchId}" : $"match-{matchId}-team-{teamId}";

        public Task<bool> JoinMatch(int matchId) => JoinRoomAsync(matchId, null);

        public Task<bool> JoinPrivateChat(int matchId, int teamId) => JoinRoomAsync(matchId, teamId);

        private async Task<bool> JoinRoomAsync(int matchId, int? teamId)
        {
            var userId = CurrentUserId(Context.User);

            if (userId is null || TokenExpired(Context.User))
                return false;

            // The stamp check the watcher runs every 30 seconds belongs at
            // the door too: without it a token minted before a password
            // change could join, listen until the first recheck, and
            // auto-reconnect forever, 30 seconds at a time.
            if (!await StampMatchesAsync(userId, Context.User))
                return false;

            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, userId);

            if (!await _chat.CanAccessAsync(matchId, userId, canManage, teamId))
                return false;

            // The client may have disconnected during the checks above;
            // joining a group and registering a watcher for a dead
            // connection would leave a zombie rechecking the database
            // until the token expires.
            if (Context.ConnectionAborted.IsCancellationRequested)
                return false;

            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(matchId, teamId));
            StartWatcher(matchId, userId, teamId);
            return true;
        }

        public Task LeaveMatch(int matchId) => LeaveRoomAsync(matchId, null);

        public Task LeavePrivateChat(int matchId, int teamId) => LeaveRoomAsync(matchId, teamId);

        private Task LeaveRoomAsync(int matchId, int? teamId)
        {
            StopWatcher(Context.ConnectionId, matchId, teamId);
            return Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(matchId, teamId));
        }

        public override Task OnDisconnectedAsync(Exception? exception)
        {
            foreach (var key in Watchers.Keys.Where(k => k.StartsWith(Context.ConnectionId + ":", StringComparison.Ordinal)))
            {
                if (Watchers.TryRemove(key, out var watcher))
                    // Cancel only: the watcher task owns disposal in its
                    // finally, so disposing here could race a task still
                    // holding the token.
                    watcher.Cancel();
            }

            return base.OnDisconnectedAsync(exception);
        }

        private void StartWatcher(int matchId, string userId, int? teamId)
        {
            // Already gone (disconnected during the join checks): a watcher
            // registered now would never be stopped by OnDisconnectedAsync,
            // which already ran.
            if (Context.ConnectionAborted.IsCancellationRequested)
                return;

            var key = WatcherKey(Context.ConnectionId, matchId, teamId);
            // Linked to the connection so a disconnect stops the watcher
            // even if OnDisconnectedAsync somehow misses it.
            var watcher = CancellationTokenSource.CreateLinkedTokenSource(Context.ConnectionAborted);
            if (!Watchers.TryAdd(key, watcher))
            {
                watcher.Dispose();
                return;
            }

            var connectionId = Context.ConnectionId;
            var caller = Context;
            var claims = Context.User;
            var token = watcher.Token;

            // No token passed to Task.Run: a pre-cancelled token would keep
            // the delegate (and its finally, which disposes the source)
            // from ever running.
            _ = Task.Run(async () =>
            {
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        await Task.Delay(RecheckInterval, token);

                        WatcherVerdict verdict;
                        try
                        {
                            verdict = TokenExpired(claims)
                                ? WatcherVerdict.ConnectionLost
                                : await StillAllowedAsync(matchId, userId, claims, teamId);
                        }
                        catch (Exception) when (!token.IsCancellationRequested)
                        {
                            // A transient failure (DB hiccup) must not kill
                            // the watcher and leave this connection receiving
                            // forever with no revocation check. Retry next tick.
                            continue;
                        }

                        if (token.IsCancellationRequested)
                            return;

                        if (verdict == WatcherVerdict.Allowed)
                            continue;

                        try
                        {
                            await _hubContext.Groups.RemoveFromGroupAsync(connectionId, GroupName(matchId, teamId));
                            if (verdict == WatcherVerdict.ConnectionLost)
                            {
                                // The whole match is lost (admin removed, team
                                // taken out, stamp rotated, token expired): the
                                // connection goes, not just this group.
                                caller.Abort();
                            }
                            // ChannelLost (one private chat, e.g. that team was
                            // reverted out while an admin still runs the match)
                            // removes only this group; the shared room and the
                            // other private chat keep flowing.
                            return;
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            // The removal itself failed transiently. Dying
                            // here would leave the connection receiving with
                            // no revocation check — exactly what the guard
                            // above exists to prevent — so log and let the
                            // next tick recompute the verdict and retry.
                            // Group removal is idempotent, and an Abort
                            // that threw leaves a connection the next tick
                            // will try to abort again.
                            _logger.LogWarning(ex,
                                "Removing connection {ConnectionId} from match {MatchId} room (team {TeamId}, verdict {Verdict}) failed; retrying next recheck.",
                                connectionId, matchId, teamId, verdict);
                            continue;
                        }
                        catch (Exception) when (token.IsCancellationRequested)
                        {
                            // The connection went away mid-removal; nothing
                            // left to revoke.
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
                    // registered a newer watcher under the same key. The
                    // source is disposed here and nowhere else, so a stop
                    // racing this task can never dispose it under the task.
                    ((ICollection<KeyValuePair<string, CancellationTokenSource>>)Watchers)
                        .Remove(new KeyValuePair<string, CancellationTokenSource>(key, watcher));
                    watcher.Dispose();
                }
            });
        }

        private enum WatcherVerdict
        {
            Allowed,
            // This channel only: leave its group, keep the connection.
            ChannelLost,
            // The match (or the session) itself: abort the connection.
            ConnectionLost,
        }

        private static string WatcherKey(string connectionId, int matchId, int? teamId) =>
            $"{connectionId}:{matchId}:{(teamId is null ? "shared" : teamId.Value.ToString())}";

        private static void StopWatcher(string connectionId, int matchId, int? teamId)
        {
            if (Watchers.TryRemove(WatcherKey(connectionId, matchId, teamId), out var watcher))
                // Cancel only; the task's finally disposes (see StartWatcher).
                watcher.Cancel();
        }

        // The stamp the token was minted under must still be the account's
        // stamp. A password change or reset rotates it, so a session the
        // owner meant to kill is recognised even though its access token
        // has not expired yet. Tokens minted before the claim existed
        // simply skip this check, at join and in the watcher alike. A
        // deleted account never matches.
        private async Task<bool> StampMatchesAsync(string userId, ClaimsPrincipal? claims)
        {
            using var scope = _scopes.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            // Only the stamp is read: project it instead of materialising
            // the whole user row. The row's existence rides along so a
            // deleted account still fails.
            var row = await users.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.SecurityStamp })
                .SingleOrDefaultAsync();
            if (row is null)
                return false;

            var stamp = claims?.FindFirstValue("sst");
            return stamp is null
                || string.Equals(stamp, row.SecurityStamp, StringComparison.Ordinal);
        }

        private async Task<WatcherVerdict> StillAllowedAsync(int matchId, string userId, ClaimsPrincipal? claims, int? teamId)
        {
            if (!await StampMatchesAsync(userId, claims))
                return WatcherVerdict.ConnectionLost;

            using var scope = _scopes.CreateScope();
            var admins = scope.ServiceProvider.GetRequiredService<ITournamentAdminService>();
            var chat = scope.ServiceProvider.GetRequiredService<IMatchChatService>();
            var canManage = await admins.CanManageMatchAsync(matchId, userId);

            // Losing the shared room means losing the match. Losing only a
            // private channel (that team reverted out from under an admin
            // who still runs the match) must not abort a connection that
            // legitimately holds the other rooms.
            if (!await chat.CanAccessAsync(matchId, userId, canManage, null))
                return WatcherVerdict.ConnectionLost;
            if (teamId is not null
                && !await chat.CanAccessAsync(matchId, userId, canManage, teamId))
                return WatcherVerdict.ChannelLost;
            return WatcherVerdict.Allowed;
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
