using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValorantTournament.Application.DTOs.FeedbackDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class FeedbackController : ControllerBase
    {
        private readonly IFeedbackService _feedbackService;

        public FeedbackController(IFeedbackService feedbackService)
        {
            _feedbackService = feedbackService;
        }

        // Public: the contact page. Signed in or not, anyone can send one.
        [AllowAnonymous]
        [HttpPost]
        [RequestSizeLimit(16_384)]
        public async Task<IActionResult> Create([FromBody] CreateFeedbackDTO createFeedbackDTO)
        {
            // MapToIPv4 like the rate limiter's ClientIp and login:
            // behind a dual-stack socket the same sender arrives as
            // ::ffff:1.2.3.4 here and 1.2.3.4 there, and the feedback
            // per-IP window must not split into two buckets.
            var ip = HttpContext.Connection.RemoteIpAddress;
            if (ip is not null && ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            var ipAddress = ip?.ToString();
            var result = await _feedbackService.CreateAsync(createFeedbackDTO, ipAddress, CurrentUserId);

            if (result.RateLimited)
            {
                var tooMany = ApiResponse.BadRequest(
                    new List<string> { result.Message },
                    HttpStatusCode.TooManyRequests);

                return StatusCode(StatusCodes.Status429TooManyRequests, tooMany);
            }

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            return Ok(ApiResponse.Success(result.Message));
        }

        // Admin panel: newest first, paged.
        [Authorize(Roles = "Admin")]
        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        {
            var result = await _feedbackService.ListAsync(page, pageSize);
            var response = ApiResponse.Success(result, "Feedback retrieved successfully");
            return Ok(response);
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}
