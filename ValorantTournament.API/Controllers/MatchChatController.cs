using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.API.Hubs;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.DTOs.ChatDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    // Per-match chat: the two captains and the admin. The captain posts the result screenshot
    // here and the admin enters the score on the match page.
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

        [HttpGet]
        public async Task<IActionResult> Get(int matchId)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _matchChatService.GetAsync(matchId, CurrentUserId!, canManage);

            if (!result.IsSuccess)
            {
                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        // Every post can carry a screenshot, so the room has its own budget instead of
        // riding the global per-IP limit.
        [EnableRateLimiting(RateLimitPolicies.ChatUpload)]
        [HttpPost]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> Send(int matchId, [FromForm] SendMatchMessageForm form)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _matchChatService.SendAsync(matchId, CurrentUserId!, canManage, form.Body, form.Image);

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

            if (result.Sent is not null)
                await _hub.Clients.Group(MatchChatHub.GroupName(matchId)).SendAsync("MessageReceived", result.Sent);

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
