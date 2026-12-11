using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using System.Text.RegularExpressions;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;

namespace ValorantTournament.API.Hubs
{
    // Read-only live feed for a match room. Messages are posted through the controller so the
    // screenshot upload and the checks live in one place; the hub only pushes them out.
    [Authorize]
    public class MatchChatHub : Hub
    {
        private readonly IMatchChatService _chat;

        public MatchChatHub(IMatchChatService chat)
        {
            _chat = chat;
        }

        public static string GroupName(int matchId) => $"match-{matchId}";

        public async Task<bool> JoinMatch(int matchId)
        {
            var userId = CurrentUserId(Context.User);
            var isAdmin = Context.User?.IsInRole("Admin") ?? false;

            if (userId is null)
                return false;

            if (!await _chat.CanAccessAsync(matchId, userId, isAdmin))
                return false;

            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(matchId));
            return true;
        }

        public Task LeaveMatch(int matchId) =>
            Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(matchId));

        private static string? CurrentUserId(ClaimsPrincipal? user) =>
            user?.FindFirstValue("uid")
            ?? user?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user?.FindFirstValue("sub")
            ?? user?.FindFirstValue("nameid");
    }
}
