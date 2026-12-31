using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.API.Controllers;
using ValorantTournament.API.Hubs;
using ValorantTournament.Application.DTOs.BracketDTOs;
using ValorantTournament.Application.DTOs.MatchDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class BracketController : ControllerBase
    {
        private readonly IBracketService _bracketService;
        private readonly ITournamentAdminService _tournamentAdmins;
        private readonly IHubContext<MatchChatHub> _hub;

        public BracketController(IBracketService bracketService, ITournamentAdminService tournamentAdmins,
            IHubContext<MatchChatHub> hub)
        {
            _bracketService = bracketService;
            _tournamentAdmins = tournamentAdmins;
            _hub = hub;
        }

        // Public page: the whole bracket, upper and lower, plus the grand final.
        [HttpGet("{tournamentId:int}")]
        public async Task<IActionResult> Get(int tournamentId)
        {
            var canManage = await _tournamentAdmins.CanManageAsync(tournamentId, CurrentUserId);
            var result = await _bracketService.GetAsync(tournamentId, canManage);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Tournament)]
        [HttpPost("{tournamentId:int}/generate")]
        public async Task<IActionResult> Generate(int tournamentId, [FromBody] GenerateBracketDTO generateBracketDTO)
        {
            var result = await _bracketService.GenerateAsync(tournamentId, generateBracketDTO);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            // The DTO GenerateAsync already built: throwing it away made the
            // client refetch the whole bracket it had just been handed.
            var response = ApiResponse.Created(result, "Bracket generated successfully");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Round)]
        [HttpPatch("round/{roundId:int}/time")]
        public async Task<IActionResult> SetRoundTime(int roundId, [FromBody] SetRoundTimeDTO setRoundTimeDTO)
        {
            var result = await _bracketService.SetRoundTimeAsync(roundId, setRoundTimeDTO);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            // Every match in the round may have just opened or
            // locked; captains waiting on those pages refetch live
            // instead of staring at the old time.
            await MatchChatHub.BroadcastChangedAsync(_hub, result.AffectedMatchIds);
            var response = ApiResponse.Success(result, "Round time updated successfully");
            return Ok(response);
        }

        [HttpGet("{tournamentId:int}/standings")]
        public async Task<IActionResult> GetStandings(int tournamentId)
        {
            var result = await _bracketService.GetStandingsAsync(tournamentId);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Tournament)]
        [HttpPost("{tournamentId:int}/publish")]
        public async Task<IActionResult> Publish(int tournamentId)
        {
            var result = await _bracketService.PublishAsync(tournamentId, CurrentUserId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            return Ok(ApiResponse.Success(result, "Bracket published."));
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}