using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.Application.DTOs.VetoDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;
using Microsoft.AspNetCore.SignalR;
using ValorantTournament.API.Hubs;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class VetoController : ControllerBase
    {
        private readonly IVetoService _vetoService;
        private readonly IHubContext<MatchChatHub> _hub;
        private readonly ITournamentAdminService _tournamentAdmins;

        public VetoController(IVetoService vetoService, IHubContext<MatchChatHub> hub, ITournamentAdminService tournamentAdmins)
        {
            _vetoService = vetoService;
            _hub = hub;
            _tournamentAdmins = tournamentAdmins;
        }

        [HttpGet("{matchId:int}")]
        public async Task<IActionResult> Get(int matchId)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _vetoService.GetAsync(matchId, CurrentUserId!, canManage);

            if (!result.IsSuccess)
            {
                // A missing match, or a veto nobody started yet, is not a permission
                // problem: 403 told the client the visitor was not allowed to look.
                if (result.Message is "Match not found." or "The veto has not started yet.")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpPost("{matchId:int}/start")]
        public async Task<IActionResult> Start(int matchId)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _vetoService.StartAsync(matchId, CurrentUserId!, canManage);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            // The other captain sees the first step
            await _hub.Clients.Group(MatchChatHub.GroupName(matchId)).SendAsync("VetoChanged", matchId);

            var response = ApiResponse.Success(result, "Veto started");
            return Ok(response);
        }

        [HttpPost("{matchId:int}/steps/{stepNumber:int}")]
        public async Task<IActionResult> Act(int matchId, int stepNumber, [FromBody] VetoActionDTO vetoActionDTO)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _vetoService.ActAsync(matchId, stepNumber, vetoActionDTO, CurrentUserId!, canManage);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await _hub.Clients.Group(MatchChatHub.GroupName(matchId)).SendAsync("VetoChanged", matchId);

            var response = ApiResponse.Success(result, "Veto saved");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpPost("{matchId:int}/reset")]
        public async Task<IActionResult> Reset(int matchId)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(matchId, CurrentUserId);
            var result = await _vetoService.ResetAsync(matchId, CurrentUserId!, canManage);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await _hub.Clients.Group(MatchChatHub.GroupName(matchId)).SendAsync("VetoChanged", matchId);

            var response = ApiResponse.Success(result, "Veto reset");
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
