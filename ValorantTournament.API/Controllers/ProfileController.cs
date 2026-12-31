using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.DTOs.ProfileDTOs;
using ValorantTournament.Application.Interfaces.AuthenticationInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    // A player's own account data. The user id always comes from the token, so
    // there is no way to name somebody else's account in a request body; the one
    // route that takes a user id is the admin's read of the change log.
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class ProfileController : ControllerBase
    {
        private readonly IProfileService _profileService;

        public ProfileController(IProfileService profileService)
        {
            _profileService = profileService;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var profile = await _profileService.GetAsync(CurrentUserId!, HttpContext.RequestAborted);
            if (profile is null)
                return NotFound(ApiResponse.NotFound("Account not found."));

            return Ok(ApiResponse.Success(profile, "Profile retrieved successfully"));
        }

        [HttpPut]
        public async Task<IActionResult> Update([FromBody] UpdateProfileDTO updateDTO)
        {
            var result = await _profileService.UpdateAsync(CurrentUserId!, updateDTO, HttpContext.RequestAborted);
            return Respond(result);
        }

        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("change-password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangeProfilePasswordDTO changeDTO)
        {
            // The cookie names the session making the request, so it can survive
            // while every other session is revoked.
            var result = await _profileService.ChangePasswordAsync(
                CurrentUserId!, changeDTO, Request.Cookies["refreshToken"],
                HttpContext.RequestAborted);
            return Respond(result);
        }

        // Same budget as forgot/reset password: both mail a guessable code.
        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("email/request-change")]
        public async Task<IActionResult> RequestEmailChange([FromBody] RequestEmailChangeDTO requestDTO)
        {
            var result = await _profileService.RequestEmailChangeAsync(
                CurrentUserId!, requestDTO, HttpContext.RequestAborted);
            return Respond(result);
        }

        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("email/confirm")]
        public async Task<IActionResult> ConfirmEmailChange([FromBody] ConfirmEmailChangeDTO confirmDTO)
        {
            var result = await _profileService.ConfirmEmailChangeAsync(
                CurrentUserId!, confirmDTO, Request.Cookies["refreshToken"],
                HttpContext.RequestAborted);
            return Respond(result);
        }

        // Main admin only: settling an identity dispute means reading the trail
        // of an account that is not yours.
        [Authorize(Roles = "Admin")]
        [HttpGet("{userId}/changes")]
        public async Task<IActionResult> GetChanges(string userId, [FromQuery] int take = 50)
        {
            var changes = await _profileService.GetChangesAsync(userId, take, HttpContext.RequestAborted);
            if (changes is null)
                return NotFound(ApiResponse.NotFound("Account not found."));

            return Ok(ApiResponse.Success(changes, "Profile changes retrieved successfully"));
        }

        private IActionResult Respond(ProfileResponseDTO result)
        {
            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(
                    new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(badRequest);
            }

            return Ok(ApiResponse.Success(result, result.Message));
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}
