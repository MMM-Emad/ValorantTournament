using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services.AuthenticationServices;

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

        // Joining is not a lifetime pass. A connection that stays open while its
        // owner loses the room — tournament admin removed, a revert taking their
        // team out of the match, a password change after a compromise — would
        // otherwise keep receiving chat (lobby party codes included) and veto
        // updates until they closed the tab, long past the access token's expiry.
        // Joined connections are re-checked and dropped the moment they no
        // longer belong, and at token expiry so the client reconnects with a
        // refreshed token instead of riding the old one forever.
        //
        // The recheck used to be one Task.Run watcher per joined channel,
        // each waking every 30 seconds in lockstep to run 5-7 queries of
        // its own: at a round opening (150 matches, ~1,040 channels) that
        // was ~5,700 queries per tick, all at once, against a 100-connection
        // pool. It is now a single sweep loop over a registry keyed by
        // connection id: stamps go through the shared SecurityStampCache
        // (the same one REST validation uses, invalidated on rotation),
        // and the access facts for every watched match are loaded in four
        // batched projection queries, however many connections there are.
        // The sweep is hosted (MatchChatRevocationSweepService) and is
        // now the backstop: the known access-loss moments evict
        // immediately through IMatchChatConnectionRevoker, and the
        // sweep catches everything else (a revert moving a team out,
        // token expiry) within one interval.
        private static readonly ConcurrentDictionary<string, ConnectionState> Connections = new();
        internal static readonly TimeSpan RecheckInterval = TimeSpan.FromSeconds(30);

        private readonly record struct ChannelKey(int MatchId, int? TeamId);

        private sealed class ConnectionState
        {
            public required string UserId { get; init; }
            public required string? StampClaim { get; init; }
            public required DateTimeOffset? ExpiresAt { get; init; }
            public required HubCallerContext Caller { get; init; }
            public ConcurrentDictionary<ChannelKey, byte> Channels { get; } = new();
            // Serialises channel add/remove against the registry removal
            // when the last channel goes, so a leave+rejoin cannot register
            // a channel on a state that is no longer in the registry.
            public object Sync { get; } = new();
        }

        public MatchChatHub(
            IMatchChatService chat,
            ITournamentAdminService tournamentAdmins,
            IServiceScopeFactory scopes)
        {
            _chat = chat;
            _tournamentAdmins = tournamentAdmins;
            _scopes = scopes;
        }

        // The shared room (and veto updates) ride the match group; each
        // private admin chat has its own group, joined only after the
        // same captain/admin check the REST endpoints run.
        public static string GroupName(int matchId, int? teamId = null) =>
            teamId is null ? $"match-{matchId}" : $"match-{matchId}-team-{teamId}";

        // Push a change to every affected match room, not only the
        // match that was acted on: a deciding result places teams
        // into the next/loser matches (and the resolver may walk
        // them further through byes), a revert pulls them back out
        // and clears downstream vetoes, a withdrawal forfeits and
        // advances survivors, a round-time move opens or locks a
        // whole round. Captains already sitting on those match/veto
        // pages refetch on either event; both are sent because a
        // downstream veto may have been cancelled or cleared along
        // with the match change. Per-id sends keep the payload the
        // id of the room being told.
        public static async Task BroadcastChangedAsync(
            IHubContext<MatchChatHub> hub, IEnumerable<int> matchIds)
        {
            foreach (var matchId in matchIds.Distinct())
            {
                var group = hub.Clients.Group(GroupName(matchId));
                await group.SendAsync("MatchChanged", matchId);
                await group.SendAsync("VetoChanged", matchId);
            }
        }

        public Task<bool> JoinMatch(int matchId) => JoinRoomAsync(matchId, null);

        public Task<bool> JoinPrivateChat(int matchId, int teamId) => JoinRoomAsync(matchId, teamId);

        // One connection serves one page: shared room plus at most two
        // private channels, a few matches across tabs at worst. Past ten
        // rooms it is farming groups, and every joined room is sweep
        // work every 30 seconds — refuse before the access queries run.
        private const int MaxRoomsPerConnection = 10;

        private async Task<bool> JoinRoomAsync(int matchId, int? teamId)
        {
            if (Connections.TryGetValue(Context.ConnectionId, out var existing)
                && existing.Channels.Count >= MaxRoomsPerConnection
                && !existing.Channels.ContainsKey(new ChannelKey(matchId, teamId)))
                return false;

            var userId = CurrentUserId(Context.User);

            if (userId is null || TokenExpired(Context.User))
                return false;

            // The stamp check the sweep runs every interval belongs at
            // the door too: without it a token minted before a password
            // change could join, listen until the first recheck, and
            // auto-reconnect forever, one interval at a time.
            if (!await StampMatchesAsync(userId, Context.User))
                return false;

            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, userId);

            if (!await _chat.CanAccessAsync(matchId, userId, canManage, teamId))
                return false;

            // The client may have disconnected during the checks above;
            // joining a group and registering a dead connection would
            // leave a zombie in the registry until token expiry.
            if (Context.ConnectionAborted.IsCancellationRequested)
                return false;

            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(matchId, teamId));
            RegisterChannel(matchId, userId, teamId);

            // Disconnected between the check and the registration, after
            // OnDisconnectedAsync already ran: unregister again rather
            // than sit in the registry rechecking a dead connection.
            if (Context.ConnectionAborted.IsCancellationRequested)
            {
                UnregisterChannel(Context.ConnectionId, matchId, teamId);
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(matchId, teamId));
                return false;
            }

            return true;
        }

        public Task LeaveMatch(int matchId) => LeaveRoomAsync(matchId, null);

        public Task LeavePrivateChat(int matchId, int teamId) => LeaveRoomAsync(matchId, teamId);

        private Task LeaveRoomAsync(int matchId, int? teamId)
        {
            UnregisterChannel(Context.ConnectionId, matchId, teamId);
            return Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(matchId, teamId));
        }

        public override Task OnDisconnectedAsync(Exception? exception)
        {
            // O(1): the registry is keyed by connection id. The old
            // per-channel watcher dictionary had to be scanned for this
            // connection's keys, locking it against every other watcher.
            Connections.TryRemove(Context.ConnectionId, out _);
            return base.OnDisconnectedAsync(exception);
        }

        private void RegisterChannel(int matchId, string userId, int? teamId)
        {
            while (true)
            {
                var state = Connections.GetOrAdd(Context.ConnectionId, _ => new ConnectionState
                {
                    UserId = userId,
                    StampClaim = Context.User?.FindFirstValue("sst"),
                    ExpiresAt = TokenExpiry(Context.User),
                    Caller = Context,
                });
                lock (state.Sync)
                {
                    // A concurrent leave of the last channel may have
                    // removed this state from the registry after GetOrAdd
                    // returned it; registering on it would orphan the
                    // channel with no recheck. Retry on the live entry.
                    if (!Connections.TryGetValue(Context.ConnectionId, out var live) || live != state)
                        continue;
                    state.Channels[new ChannelKey(matchId, teamId)] = 0;
                    return;
                }
            }
        }

        private static void UnregisterChannel(string connectionId, int matchId, int? teamId)
        {
            if (!Connections.TryGetValue(connectionId, out var state))
                return;
            lock (state.Sync)
            {
                state.Channels.TryRemove(new ChannelKey(matchId, teamId), out _);
                if (state.Channels.IsEmpty)
                    // Only our own entry: a rejoin may have registered a
                    // newer state under the same connection id.
                    ((ICollection<KeyValuePair<string, ConnectionState>>)Connections)
                        .Remove(new KeyValuePair<string, ConnectionState>(connectionId, state));
            }
        }

        // Immediate eviction, called through
        // IMatchChatConnectionRevoker the moment access is lost
        // (captaincy handed over, tournament admin removed, password
        // changed/reset, email change confirmed) instead of waiting
        // for the next sweep. Best-effort per connection: a failed
        // group removal is logged and left for the sweep, which
        // recomputes the same verdict within one interval — the
        // committed change that triggered this must not fail on it.
        internal static async Task RevokeUserAsync(
            IHubContext<MatchChatHub> hubContext, ILogger logger, string userId)
        {
            foreach (var (connectionId, state) in Connections)
            {
                if (state.UserId != userId)
                    continue;
                try
                {
                    foreach (var channel in state.Channels.Keys.ToArray())
                        await hubContext.Groups.RemoveFromGroupAsync(
                            connectionId, GroupName(channel.MatchId, channel.TeamId));
                    state.Caller.Abort();
                    Connections.TryRemove(connectionId, out _);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "Immediately revoking match chat connection {ConnectionId} (user {UserId}) failed; the sweep will retry.",
                        connectionId, userId);
                }
            }
        }

        internal static Task RevokeMatchAsync(
            IHubContext<MatchChatHub> hubContext, ILogger logger,
            int matchId, string userId) =>
            RevokeUserFromMatchesAsync(hubContext, logger, userId, new[] { matchId });

        internal static async Task RevokeUserFromMatchesAsync(
            IHubContext<MatchChatHub> hubContext, ILogger logger,
            string userId, IReadOnlyCollection<int> matchIds)
        {
            if (matchIds.Count == 0)
                return;
            var matches = matchIds.ToHashSet();
            foreach (var (connectionId, state) in Connections)
            {
                if (state.UserId != userId)
                    continue;
                var lost = state.Channels.Keys
                    .Where(c => matches.Contains(c.MatchId))
                    .ToArray();
                if (lost.Length == 0)
                    continue;
                try
                {
                    foreach (var channel in lost)
                    {
                        await hubContext.Groups.RemoveFromGroupAsync(
                            connectionId, GroupName(channel.MatchId, channel.TeamId));
                        UnregisterChannel(connectionId, channel.MatchId, channel.TeamId);
                    }
                    // Left with no rooms: abort, like the sweep does
                    // when the shared room is lost, so the client
                    // reconnects and rejoins only what it still may
                    // instead of sitting joined to nothing. Rooms
                    // outside the revoked set keep the connection.
                    if (state.Channels.IsEmpty)
                    {
                        state.Caller.Abort();
                        Connections.TryRemove(connectionId, out _);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "Immediately revoking match chat connection {ConnectionId} (user {UserId}) failed; the sweep will retry.",
                        connectionId, userId);
                }
            }
        }

        private sealed record MatchFacts(
            int TournamentId, int? TeamAId, int? TeamBId, MatchStatus Status,
            DateTime? ScheduledAt, DateTime? RoundScheduledAt, DateTime? BracketPublishedAt);

        // Run by MatchChatRevocationSweepService (a hosted
        // BackgroundService) on RecheckInterval, so shutdown cancels
        // the wait and an in-flight sweep instead of an unowned
        // Task.Run loop outliving the host.
        internal static async Task SweepAsync(
            IServiceScopeFactory scopes,
            IHubContext<MatchChatHub> hubContext,
            ILogger logger,
            CancellationToken cancellationToken = default)
        {
            // One snapshot of connections AND their channels, taken
            // before any query runs. Reading Channels again at verdict
            // time judged rooms joined while the queries were in
            // flight: their match was not in the loaded facts, so the
            // sweep read it as deleted and aborted a healthy
            // connection. Channels joined mid-sweep are judged next
            // tick, one interval later at worst.
            var snapshot = Connections
                .Select(c => (c.Key, c.Value, Channels: c.Value.Channels.Keys.ToArray()))
                .ToArray();
            if (snapshot.Length == 0)
                return;

            var now = DateTimeOffset.UtcNow;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // --- Session verdicts: token expiry, then stamp. ---
            // One cache validation per distinct (user, claim), not per
            // channel: a captain's two channels and an admin's three
            // share one answer, and the shared cache means REST traffic
            // keeps entries warm and a password change (which
            // invalidates) is seen on the next sweep.
            var sessionLost = new HashSet<string>();
            var stampChecks = snapshot
                .Where(c => c.Value.ExpiresAt is null || c.Value.ExpiresAt > now)
                .Select(c => (c.Value.UserId, c.Value.StampClaim))
                .Distinct()
                .ToList();
            // One bulk validation: fresh cache entries answer in
            // memory, every miss rides a single WHERE Id IN query.
            // The per-user loop this replaces fired up to ~1,000
            // sequential stamp queries in one tick when the 60s TTL
            // expired under a full crowd.
            var verdicts = await SecurityStampCache.Shared.ValidateManyAsync(
                stampChecks,
                async userIds => (await db.Users
                    .AsNoTracking()
                    .Where(u => userIds.Contains(u.Id))
                    .Select(u => new { u.Id, u.SecurityStamp })
                    .ToListAsync(cancellationToken))
                    .ToDictionary(u => u.Id, u => u.SecurityStamp ?? string.Empty));
            foreach (var (connectionId, state, _) in snapshot)
            {
                if (state.ExpiresAt is not null && state.ExpiresAt <= now)
                    sessionLost.Add(connectionId);
                else if (!verdicts.TryGetValue((state.UserId, state.StampClaim), out var valid) || !valid)
                    sessionLost.Add(connectionId);
            }

            // --- Access facts for every watched match, batched. ---
            var live = snapshot.Where(c => !sessionLost.Contains(c.Key)).ToArray();
            var matchIds = live
                .SelectMany(c => c.Channels.Select(k => k.MatchId))
                .Distinct()
                .ToList();

            var matches = matchIds.Count == 0
                ? new Dictionary<int, MatchFacts>()
                : await db.Matches
                    .AsNoTracking()
                    .Where(m => matchIds.Contains(m.Id))
                    .Select(m => new
                    {
                        m.Id,
                        m.TournamentId,
                        m.TeamAId,
                        m.TeamBId,
                        m.Status,
                        m.ScheduledAt,
                        RoundScheduledAt = m.Round.ScheduledAt,
                        BracketPublishedAt = m.Tournament.BracketPublishedAt,
                    })
                    .ToDictionaryAsync(m => m.Id, m => new MatchFacts(
                        m.TournamentId, m.TeamAId, m.TeamBId, m.Status,
                        m.ScheduledAt, m.RoundScheduledAt, m.BracketPublishedAt), cancellationToken);

            var teamIds = matches.Values
                .SelectMany(m => new[] { m.TeamAId, m.TeamBId })
                .OfType<int>()
                .Distinct()
                .ToList();
            var captains = teamIds.Count == 0
                ? new Dictionary<int, string>()
                : await db.Teams
                    .AsNoTracking()
                    .Where(t => teamIds.Contains(t.Id))
                    .Select(t => new { t.Id, t.CaptainUserId })
                    .ToDictionaryAsync(t => t.Id, t => t.CaptainUserId, cancellationToken);

            var userIds = live.Select(c => c.Value.UserId).Distinct().ToList();
            var mainAdmins = userIds.Count == 0
                ? new HashSet<string>()
                : (await db.UserRoles
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
                    .Where(x => userIds.Contains(x.UserId) && x.Name == "Admin")
                    .Select(x => x.UserId)
                    .ToListAsync(cancellationToken)).ToHashSet();

            var tournamentIds = matches.Values.Select(m => m.TournamentId).Distinct().ToList();
            var scopedAdmins = tournamentIds.Count == 0 || userIds.Count == 0
                ? new HashSet<(int, string)>()
                : (await db.TournamentAdmins
                    .AsNoTracking()
                    .Where(a => tournamentIds.Contains(a.TournamentId) && userIds.Contains(a.UserId))
                    .Select(a => new { a.TournamentId, a.UserId })
                    .ToListAsync(cancellationToken))
                    .Select(a => (a.TournamentId, a.UserId))
                    .ToHashSet();

            bool CanManage(MatchFacts match, string userId) =>
                mainAdmins.Contains(userId) || scopedAdmins.Contains((match.TournamentId, userId));

            // The CanAccessAsync rule, on the batched facts: a private
            // channel exists only for a team in the match (admins too);
            // admins bypass the published/open gate; captains need the
            // bracket published and the match open, and the private
            // room is that team's captain alone.
            bool CanAccess(MatchFacts match, string userId, bool isAdmin, int? teamId)
            {
                if (teamId is not null && teamId != match.TeamAId && teamId != match.TeamBId)
                    return false;
                if (isAdmin)
                    return true;
                if (match.BracketPublishedAt is null)
                    return false;
                var opensAt = match.ScheduledAt ?? match.RoundScheduledAt;
                var locked = match.Status is not (MatchStatus.Done or MatchStatus.Forfeit or MatchStatus.Bye)
                    && (opensAt is null
                        || DateTime.SpecifyKind(opensAt.Value, DateTimeKind.Utc) > now.UtcDateTime);
                if (locked)
                    return false;
                if (teamId is not null)
                    return captains.TryGetValue(teamId.Value, out var captain) && captain == userId;
                return (match.TeamAId is not null
                        && captains.TryGetValue(match.TeamAId.Value, out var captainA) && captainA == userId)
                    || (match.TeamBId is not null
                        && captains.TryGetValue(match.TeamBId.Value, out var captainB) && captainB == userId);
            }

            // --- Apply verdicts. ---
            foreach (var (connectionId, state, channels) in snapshot)
            {
                if (state.Caller.ConnectionAborted.IsCancellationRequested)
                {
                    Connections.TryRemove(connectionId, out _);
                    continue;
                }

                var connectionLost = sessionLost.Contains(connectionId);
                var lostChannels = new List<ChannelKey>();

                if (!connectionLost)
                {
                    // Losing the shared room means losing the match.
                    // Losing only a private channel (that team reverted
                    // out from under an admin who still runs the match)
                    // must not abort a connection that legitimately
                    // holds the other rooms.
                    foreach (var channel in channels)
                    {
                        if (!matches.TryGetValue(channel.MatchId, out var match))
                        {
                            // The match itself is gone (redraw/delete):
                            // the shared-room check fails with it, so
                            // the connection goes, as the old watcher
                            // had it even for a private-only join.
                            connectionLost = true;
                            continue;
                        }

                        var isAdmin = CanManage(match, state.UserId);
                        if (!CanAccess(match, state.UserId, isAdmin, null))
                            connectionLost = true;
                        else if (channel.TeamId is not null
                            && !CanAccess(match, state.UserId, isAdmin, channel.TeamId))
                            lostChannels.Add(channel);
                    }
                }

                try
                {
                    if (connectionLost)
                    {
                        foreach (var channel in channels)
                            await hubContext.Groups.RemoveFromGroupAsync(
                                connectionId, GroupName(channel.MatchId, channel.TeamId));
                        // The whole match is lost (admin removed, team
                        // taken out, stamp rotated, token expired): the
                        // connection goes, not just its groups.
                        state.Caller.Abort();
                        Connections.TryRemove(connectionId, out _);
                    }
                    else
                    {
                        foreach (var channel in lostChannels)
                        {
                            await hubContext.Groups.RemoveFromGroupAsync(
                                connectionId, GroupName(channel.MatchId, channel.TeamId));
                            UnregisterChannel(connectionId, channel.MatchId, channel.TeamId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // The removal itself failed transiently. The registry
                    // entry stays, so the next sweep recomputes the
                    // verdict and retries — group removal is idempotent,
                    // and an Abort that threw leaves a connection the
                    // next sweep will try to abort again. Dying here
                    // would leave the connection receiving with no
                    // revocation check.
                    logger.LogWarning(ex,
                        "Revoking match chat connection {ConnectionId} (user {UserId}) failed; retrying next sweep.",
                        connectionId, state.UserId);
                }
            }
        }

        // The stamp the token was minted under must still be the account's
        // stamp. A password change or reset rotates it, so a session the
        // owner meant to kill is recognised even though its access token
        // has not expired yet. Tokens minted before the claim existed
        // simply skip this check, at join and in the sweep alike. A
        // deleted account never matches.
        private async Task<bool> StampMatchesAsync(string userId, ClaimsPrincipal? claims)
        {
            var stamp = claims?.FindFirstValue("sst");
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            if (stamp is null)
                return await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId);

            return await SecurityStampCache.Shared.ValidateAsync(userId, stamp, async () =>
            {
                var row = await db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.SecurityStamp })
                    .SingleOrDefaultAsync();
                return row is null ? null : row.SecurityStamp ?? string.Empty;
            });
        }

        private static DateTimeOffset? TokenExpiry(ClaimsPrincipal? user)
        {
            var exp = user?.FindFirstValue("exp");
            return exp is not null && long.TryParse(exp, out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
        }

        private static bool TokenExpired(ClaimsPrincipal? user)
        {
            var expiry = TokenExpiry(user);
            return expiry is not null && expiry <= DateTimeOffset.UtcNow;
        }

        private static string? CurrentUserId(ClaimsPrincipal? user) =>
            user?.FindFirstValue("uid")
            ?? user?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user?.FindFirstValue("sub")
            ?? user?.FindFirstValue("nameid");
    }
}
