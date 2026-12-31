using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.API.Hubs;
using ValorantTournament.API.Middleware;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.DTOs.ChatDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    // Per-match chat: a shared room for the two captains and the admin (the
    // captain posts the result screenshot there), plus a private room per
    // team for that captain and the admin. teamId picks the room.
    [Route("api/match/{matchId:int}/chat")]
    [ApiController]
    [Authorize]
    public class MatchChatController : ControllerBase
    {
        private readonly IMatchChatService _matchChatService;
        private readonly IHubContext<MatchChatHub> _hub;
        private readonly ITournamentAdminService _tournamentAdmins;

        public MatchChatController(IMatchChatService matchChatService, IHubContext<MatchChatHub> hub, ITournamentAdminService tournamentAdmins)
        {
            _matchChatService = matchChatService;
            _hub = hub;
            _tournamentAdmins = tournamentAdmins;
        }

        // beforeId pages backwards from the oldest message the client
        // holds; omitted is the latest page.
        [HttpGet]
        public async Task<IActionResult> Get(int matchId, [FromQuery] int? teamId = null, [FromQuery] int? beforeId = null)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _matchChatService.GetAsync(matchId, CurrentUserId!, canManage, teamId, beforeId);

            if (!result.IsSuccess)
            {
                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        // The room has its own budget instead of riding the global
        // per-IP limit: 50 messages a minute, screenshots additionally
        // 10 a minute (ChatImageBucketMiddleware flags them).
        [EnableRateLimiting(RateLimitPolicies.ChatUpload)]
        [HttpPost]
        [RequestBodySizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Send(int matchId, [FromForm] SendMatchMessageForm form)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _matchChatService.SendAsync(matchId, CurrentUserId!, canManage, form.Body, form.Image, form.TeamId, HttpContext.RequestAborted);

            if (!result.IsSuccess)
            {
                // Not being one of the two captains (or the admin) is a
                // permission answer, not a malformed message: 403, like the
                // GET above. Closed/read-only/empty stay 400.
                if (result.Message == "Only the two captains and the admin can post in this chat.")
                {
                    var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                    return StatusCode(StatusCodes.Status403Forbidden, forbidden);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            // Push to the room the message landed in and nowhere else: a
            // private message must never ride the shared group.
            if (result.Sent is not null)
                await _hub.Clients.Group(MatchChatHub.GroupName(matchId, form.TeamId))
                    .SendAsync("MessageReceived", result.Sent);

            var response = ApiResponse.Success(result, "Message sent");
            return Ok(response);
        }

        private bool IsAdmin => User.IsInRole("Admin");

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}
