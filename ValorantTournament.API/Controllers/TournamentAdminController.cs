using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.Application.DTOs.TournamentDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    // Who runs a tournament. Only a main admin adds or removes one, by email address;
    // a tournament admin can read the list of their own tournament and nothing more.
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class TournamentAdminController : ControllerBase
    {
        private readonly ITournamentAdminService _admins;

        public TournamentAdminController(ITournamentAdminService admins)
        {
            _admins = admins;
        }

        // The admins of one tournament. A main admin, or a tournament admin of it.
        [RequireTournamentAdmin(TournamentScope.Tournament)]
        [HttpGet("tournament/{tournamentId:int}")]
        public async Task<IActionResult> GetByTournament(int tournamentId)
        {
            var result = await _admins.ListAsync(tournamentId);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        // Main admin only. An unknown email comes back as a clear message, not a new account.
        [Authorize(Roles = "Admin")]
        [HttpPost("tournament/{tournamentId:int}")]
        public async Task<IActionResult> Add(int tournamentId, [FromBody] AddTournamentAdminDTO addTournamentAdminDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
            {
                var unauthorized = ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." });
                return Unauthorized(unauthorized);
            }

            var result = await _admins.AddAsync(tournamentId, addTournamentAdminDTO.Email, userId);

            if (!result.IsSuccess)
            {
                if (result.Message == "Tournament not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Tournament admin added");
            return Ok(response);
        }

        // Main admin only. Takes effect at once: the next request from that user is refused.
        [Authorize(Roles = "Admin")]
        [HttpDelete("tournament/{tournamentId:int}/admin/{userId}")]
        public async Task<IActionResult> Remove(int tournamentId, string userId)
        {
            var result = await _admins.RemoveAsync(tournamentId, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Tournament admin removed");
            return Ok(response);
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}