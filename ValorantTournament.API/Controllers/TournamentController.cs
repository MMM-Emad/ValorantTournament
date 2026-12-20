using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using ValorantTournament.Application.DTOs.TournamentDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class TournamentController : ControllerBase
    {
        private readonly ITournamentService _tournamentService;

        public TournamentController(ITournamentService tournamentService)
        {
            _tournamentService = tournamentService;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] string? status)
        {
            var result = await _tournamentService.GetAllAsync(status);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var result = await _tournamentService.GetByIdAsync(id);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpGet("slug/{slug}")]
        public async Task<IActionResult> GetBySlug(string slug)
        {
            var result = await _tournamentService.GetBySlugAsync(slug);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [Authorize(Roles = "Admin")]
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateTournamentDTO createTournamentDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
            {
                var unauthorized = ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." });
                return Unauthorized(unauthorized);
            }

            var result = await _tournamentService.CreateAsync(createTournamentDTO, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Tournament created successfully");
            return Ok(response);
        }

        [Authorize(Roles = "Admin")]
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateTournamentDTO updateTournamentDTO)
        {
            var result = await _tournamentService.UpdateAsync(id, updateTournamentDTO);

            if (!result.IsSuccess)
            {
                if (result.Tournament is null)
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Updated("Tournament updated successfully");
            return Ok(response);
        }

        [Authorize(Roles = "Admin")]
        [HttpPatch("{id:int}/status")]
        public async Task<IActionResult> SetStatus(int id, [FromBody] UpdateTournamentStatusDTO updateTournamentStatusDTO)
        {
            var result = await _tournamentService.SetStatusAsync(id, updateTournamentStatusDTO);

            if (!result.IsSuccess)
            {
                if (result.Tournament is null && result.Message == "Tournament not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Updated("Tournament status updated successfully");
            return Ok(response);
        }

        // One endpoint for both cases: a banner right after the create, and a replacement later.
        [Authorize(Roles = "Admin")]
        [HttpPost("{id:int}/banner")]
        public async Task<IActionResult> UploadBanner(int id, [FromForm] TournamentBannerForm form)
        {
            var result = await _tournamentService.SetBannerAsync(id, form.Banner);

            if (!result.IsSuccess)
            {
                if (result.Tournament is null && result.Message == "Tournament not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Tournament banner saved");
            return Ok(response);
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _tournamentService.DeleteAsync(id);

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

            var response = ApiResponse.Success("Tournament deleted successfully");
            return Ok(response);
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }

}
