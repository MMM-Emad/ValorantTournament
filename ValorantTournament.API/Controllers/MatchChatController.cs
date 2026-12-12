using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using ValorantTournament.API.Hubs;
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

        public MatchChatController(IMatchChatService matchChatService, IHubContext<MatchChatHub> hub)
        {
            _matchChatService = matchChatService;
            _hub = hub;
        }

        [HttpGet]
        public async Task<IActionResult> Get(int matchId)
        {
            var result = await _matchChatService.GetAsync(matchId, CurrentUserId!, IsAdmin);

            if (!result.IsSuccess)
            {
                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpPost]
        public async Task<IActionResult> Send(int matchId, [FromForm] SendMatchMessageForm form)
        {
            var result = await _matchChatService.SendAsync(matchId, CurrentUserId!, IsAdmin, form.Body, form.Image);

            if (!result.IsSuccess)
            {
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
