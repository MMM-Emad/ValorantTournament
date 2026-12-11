using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using ValorantTournament.Application.DTOs.VetoDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class VetoController : ControllerBase
    {
        private readonly IVetoService _vetoService;

        public VetoController(IVetoService vetoService)
        {
            _vetoService = vetoService;
        }

        [HttpGet("{matchId:int}")]
        public async Task<IActionResult> Get(int matchId)
        {
            var result = await _vetoService.GetAsync(matchId, CurrentUserId!, IsAdmin);

            if (!result.IsSuccess)
            {
                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpPost("{matchId:int}/start")]
        public async Task<IActionResult> Start(int matchId)
        {
            var result = await _vetoService.StartAsync(matchId, CurrentUserId!, IsAdmin);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Veto started");
            return Ok(response);
        }

        [HttpPost("{matchId:int}/steps/{stepNumber:int}")]
        public async Task<IActionResult> Act(int matchId, int stepNumber, [FromBody] VetoActionDTO vetoActionDTO)
        {
            var result = await _vetoService.ActAsync(matchId, stepNumber, vetoActionDTO, CurrentUserId!, IsAdmin);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Veto saved");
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
