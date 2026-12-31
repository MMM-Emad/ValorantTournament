using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    // The admin players directory. Contact details live here, so the scope is
    // the whole point: a main admin lists every account, a tournament admin
    // only the players of the tournaments they run, and the service decides
    // which from the caller's own rows, never from a query parameter.
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class PlayersController : ControllerBase
    {
        private readonly ITournamentAdminService _tournamentAdmins;

        public PlayersController(ITournamentAdminService tournamentAdmins)
        {
            _tournamentAdmins = tournamentAdmins;
        }

        [HttpGet]
        public async Task<IActionResult> GetPlayers([FromQuery] string? search, [FromQuery] int? tournamentId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            var userId = User.FindFirstValue("uid")
                ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")
                ?? User.FindFirstValue("nameid");

            if (userId is null)
            {
                var unauthorized = ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." });
                return Unauthorized(unauthorized);
            }

            var isMainAdmin = await _tournamentAdmins.IsMainAdminAsync(userId);
            var result = await _tournamentAdmins.ListPlayersAsync(userId, isMainAdmin, search, tournamentId, page, pageSize);

            if (!result.IsSuccess)
            {
                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }

            return Ok(ApiResponse.Success(result));
        }
    }
}
