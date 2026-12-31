using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.Application.DTOs.MatchDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.API.Hubs;
using ValorantTournament.Application.Wrappers;
using ValorantTournament.Domain.Entites;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class MatchController : ControllerBase
    {
        private readonly IMatchService _matchService;
        private readonly ITournamentAdminService _tournamentAdmins;
        private readonly IHubContext<MatchChatHub> _hub;

        public MatchController(IMatchService matchService, ITournamentAdminService tournamentAdmins, IHubContext<MatchChatHub> hub)
        {
            _matchService = matchService;
            _tournamentAdmins = tournamentAdmins;
            _hub = hub;
        }

        // Captains watching the match/veto page refetch on this instead of
        // staring at a stale score until a manual refresh. The service
        // names every match the change touched (downstream included);
        // the acted-on match is the fallback for a change that stayed
        // inside it (a time move, a removed map result).
        private Task BroadcastMatchChangedAsync(int matchId, MatchResponseDTO? result = null) =>
            MatchChatHub.BroadcastChangedAsync(_hub,
                result is { AffectedMatchIds.Count: > 0 }
                    ? result.AffectedMatchIds
                    : new[] { matchId });

        [HttpGet("tournament/{tournamentId:int}")]
        public async Task<IActionResult> GetByTournament(int tournamentId)
        {
            var canManage = await _tournamentAdmins.CanManageAsync(tournamentId, CurrentUserId);
            var result = await _matchService.GetByTournamentAsync(tournamentId, canManage);

            // A missing tournament is a 404, like GetById below; the
            // service's only failure here is "Tournament not found."
            // (an unpublished bracket is a successful empty list).
            // Answering 200 wrapped the failure in a success envelope.
            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var canManage = await _tournamentAdmins.CanManageMatchAsync(id, CurrentUserId);
            var result = await _matchService.GetByIdAsync(id, canManage);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpPatch("{id:int}/time")]
        public async Task<IActionResult> SetTime(int id, [FromBody] SetMatchTimeDTO setMatchTimeDTO)
        {
            var result = await _matchService.SetTimeAsync(id, setMatchTimeDTO);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            await BroadcastMatchChangedAsync(id);
            var response = ApiResponse.Success(result, "Match time updated successfully");
            return Ok(response);
        }

        // The admin approves each map by entering its score.The series decides itself once a
        // side reaches the maps it needs: no opponent confirmation.
        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpPost("{id:int}/maps/{mapNumber:int}/result")]
        public async Task<IActionResult> EnterMapResult(int id, int mapNumber, [FromBody] EnterMapResultDTO enterMapResultDTO)
        {
            var result = await _matchService.EnterMapResultAsync(id, mapNumber, enterMapResultDTO, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await BroadcastMatchChangedAsync(id, result);
            var response = ApiResponse.Success(result, "Map result saved");
            return Ok(response);
        }

        // A mistyped map score mid-series: only the latest entered map, only
        // while the series is still open. A decided series goes through revert.
        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpDelete("{id:int}/maps/{mapNumber:int}/result")]
        public async Task<IActionResult> RemoveLastMapResult(int id, int mapNumber)
        {
            var result = await _matchService.RemoveLastMapResultAsync(id, mapNumber, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await BroadcastMatchChangedAsync(id);
            var response = ApiResponse.Success(result, "Map result removed");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpPost("{id:int}/forfeit")]
        public async Task<IActionResult> Forfeit(int id, [FromBody] ForfeitMatchDTO forfeitMatchDTO)
        {
            var result = await _matchService.ForfeitAsync(id, forfeitMatchDTO, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await BroadcastMatchChangedAsync(id, result);
            var response = ApiResponse.Success(result, "Forfeit recorded");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpPost("{id:int}/result/revert")]
        public async Task<IActionResult> RevertResult(int id, [FromBody] RevertMatchDTO revertMatchDTO)
        {
            var result = await _matchService.RevertResultAsync(id, revertMatchDTO, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await BroadcastMatchChangedAsync(id, result);
            var response = ApiResponse.Success(result, "Result reverted");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Match)]
        [HttpGet("{id:int}/result-log")]
        public async Task<IActionResult> GetResultLog(int id)
        {
            var result = await _matchService.GetResultLogAsync(id);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}
