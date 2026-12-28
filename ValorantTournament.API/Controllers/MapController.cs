using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ValorantTournament.Application.DTOs.MapDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class MapController : ControllerBase
    {
        private readonly IMapService _mapService;

        public MapController(IMapService mapService)
        {
            _mapService = mapService;
        }

        // Admin panel: everything, active and inactive.
        [Authorize(Roles = "Admin")]
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var result = await _mapService.GetAllAsync();
            var response = ApiResponse.Success(result, "Maps retrieved successfully");
            return Ok(response);
        }

        // Veto screen: only the active pool. This is the list the veto counts to 7.
        [HttpGet("active")]
        public async Task<IActionResult> GetActive()
        {
            var result = await _mapService.GetActiveAsync();
            var response = ApiResponse.Success(result, "Active maps retrieved successfully");
            return Ok(response);
        }

        [Authorize(Roles = "Admin")]
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateMapDTO createMapDTO)
        {
            var result = await _mapService.CreateAsync(createMapDTO);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Map added successfully");
            return Ok(response);
        }

        // Name/image fix-up. There is deliberately no delete: veto steps
        // and match maps reference maps, and turning one off retires it.
        [Authorize(Roles = "Admin")]
        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] CreateMapDTO updateMapDTO)
        {
            var result = await _mapService.UpdateAsync(id, updateMapDTO);

            if (!result.IsSuccess)
            {
                if (result.Message == "Map not found!")
                    return NotFound(ApiResponse.NotFound(result.Message));

                return BadRequest(ApiResponse.BadRequest(new List<string> { result.Message }));
            }

            return Ok(ApiResponse.Success(result, "Map updated successfully"));
        }

        [Authorize(Roles = "Admin")]
        [HttpPatch("{id}/status")]
        public async Task<IActionResult> SetStatus(int id, [FromBody] UpdateMapStatusDTO updateMapStatusDTO)
        {
            var result = await _mapService.SetStatusAsync(id, updateMapStatusDTO);

            if (!result.IsSuccess)
            {
                // A missing map is a 404. Hitting the seven-active limit is the caller's
                // mistake, and answering 404 made the client say the map was gone.
                if (result.Message == "Map not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Updated("Map status updated successfully");
            return Ok(response);
        }

    }
}
