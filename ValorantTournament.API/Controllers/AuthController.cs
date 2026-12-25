using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Net;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.DTOs.AuthDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs;
using ValorantTournament.Application.Interfaces.AuthenticationInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private readonly IAuthService _authService;
        public AuthController(IAuthService authService)
        {
            _authService = authService;
        }

        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterDTO registerDTO)
        {
            var response = new ApiResponse();

            var result = await _authService.RegisterAsync(registerDTO);

            if (!result.IsRegistered)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            // Registering signs the player in, so it hands out the same refresh cookie login does.
            if (!string.IsNullOrEmpty(result.RefreshToken))
            {
                SetRefreshTokenInCookie(result.RefreshToken, result.RefreshTokenExpiration);
            }

            response = ApiResponse.Success(result, "Registered successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginDTO loginDTO)
        {
            var response = new ApiResponse();

            // The client IP scopes the progressive login delay, so guesses from one
            // address can never slow the account owner down from another. Forwarded
            // headers are already applied by the time this runs.
            var result = await _authService.LoginAsync(
                loginDTO,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                HttpContext.RequestAborted);

            if (!string.IsNullOrEmpty(result.RefreshToken))
            {
                SetRefreshTokenInCookie(result.RefreshToken, result.RefreshTokenExpiration);
            }

            response = ApiResponse.Success(result, result.Message, HttpStatusCode.OK);
            return Ok(response);
        }

        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken()
        {
            var response = new ApiResponse();

            var token = Request.Cookies["refreshToken"];

            if (string.IsNullOrEmpty(token))
            {
                response = ApiResponse.BadRequest(new List<string> { "Refresh token is required" }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            var result = await _authService.LoginWithRefreshTokenAsync(token);
            if (!result.IsAuthenticated)
            {
                response = ApiResponse.Unauthorized(new List<string> { result.Message }, HttpStatusCode.Unauthorized);
                return Unauthorized(response);
            }

            if (!string.IsNullOrEmpty(result.RefreshToken))
            {
                SetRefreshTokenInCookie(result.RefreshToken, result.RefreshTokenExpiration);
            }

            response = ApiResponse.Success(result, result.Message, HttpStatusCode.OK);
            return Ok(response);
        }

        [HttpPost("revoke-token")]
        public async Task<IActionResult> RevokeToken()
        {
            var response = new ApiResponse();
            var token = Request.Cookies["refreshToken"];

            if (string.IsNullOrEmpty(token))
            {
                response = ApiResponse.BadRequest(new List<string> { "No Refresh Token Provided" }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            var result = await _authService.RevokeTokenAsync(token);

            if (!result)
            {
                response = ApiResponse.BadRequest(new List<string> { "Token Revocation Failed" }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            Response.Cookies.Delete("refreshToken",
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.None,
                    Path = "/"
                });

            response = ApiResponse.Success(null, "Token Revoked Successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("forget-password")]
        public async Task<IActionResult> ForgetPassword([FromBody] ForgotPasswordDTO forgotPasswordDTO)
        {
            var response = new ApiResponse();
            var result = await _authService.ForgotPasswordAsync(forgotPasswordDTO);

            if (!result.IsSuccess)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            response = ApiResponse.Success(result, "Password reset code sent successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        [EnableRateLimiting(RateLimitPolicies.Auth)]
        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDTO resetPasswordDTO)
        {
            var response = new ApiResponse();
            var result = await _authService.ResetPasswordAsync(resetPasswordDTO);
            if (!result.IsAuthenticated)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }
            response = ApiResponse.Success(result, "Password reset successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("add-admin")]
        public async Task<IActionResult> AddAdmin([FromBody] AddAdminDTO addAdminDTO)
        {
            var response = new ApiResponse();
            var result = await _authService.AddAdminAsync(addAdminDTO);
            if (!result.IsSuccess)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }
            response = ApiResponse.Success(result, "Admin added successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        private void SetRefreshTokenInCookie(string refreshToken, DateTime expires)
        {
            var cookieOptions = new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.None,
                Path = "/",
                Secure = true,
                Expires = new DateTimeOffset(expires)
            };
            Response.Cookies.Append("refreshToken", refreshToken, cookieOptions);
        }
    }
}
