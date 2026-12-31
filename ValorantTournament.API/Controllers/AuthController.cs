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
        private readonly SameSiteMode _cookieSameSite;

        public AuthController(IAuthService authService, IConfiguration configuration)
        {
            _authService = authService;

            // SameSite=None is what a cross-site deployment needs, and it is also
            // what Safari and Brave treat as a third-party cookie and drop, which
            // signs those players out on every reload. Host the client and API
            // under one registrable domain (clutched.gg + api.clutched.gg, or a
            // reverse proxy) and set Auth:CookieSameSite=Lax; until then None is
            // the only setting that works cross-site at all.
            _cookieSameSite = Enum.TryParse<SameSiteMode>(
                    configuration["Auth:CookieSameSite"], ignoreCase: true, out var mode)
                ? mode
                : SameSiteMode.None;
        }

        // The cookie-only endpoints take no body and no bearer token, so without
        // this any site could form-POST a logout (or burn a refresh rotation) in
        // a signed-in player's browser. A custom header cannot be sent by a
        // plain form, and sending one cross-origin needs a CORS preflight this
        // API only grants to the real client origin.
        private bool HasClientHeader() =>
            Request.Headers.ContainsKey("X-Requested-With");

        [EnableRateLimiting(RateLimitPolicies.AuthEntry)]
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

        [EnableRateLimiting(RateLimitPolicies.AuthEntry)]
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginDTO loginDTO)
        {
            var response = new ApiResponse();

            // The client IP scopes the progressive login delay, so guesses from one
            // address can never slow the account owner down from another. Forwarded
            // headers are already applied by the time this runs.
            // MapToIPv4 like the rate limiter's ClientIp: behind a
            // dual-stack socket the same player arrives as
            // ::ffff:1.2.3.4 here and 1.2.3.4 there, and the
            // progressive-delay bucket must not split in two.
            var ip = HttpContext.Connection.RemoteIpAddress;
            if (ip is not null && ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            var result = await _authService.LoginAsync(
                loginDTO,
                ip?.ToString(),
                HttpContext.RequestAborted);

            if (!string.IsNullOrEmpty(result.RefreshToken))
            {
                SetRefreshTokenInCookie(result.RefreshToken, result.RefreshTokenExpiration);
            }

            response = ApiResponse.Success(result, result.Message, HttpStatusCode.OK);
            return Ok(response);
        }

        [EnableRateLimiting(RateLimitPolicies.Session)]
        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken()
        {
            var response = new ApiResponse();

            if (!HasClientHeader())
            {
                response = ApiResponse.Unauthorized(
                    new List<string> { "Missing client header." }, HttpStatusCode.Unauthorized);
                return Unauthorized(response);
            }

            var token = Request.Cookies["refreshToken"];

            if (string.IsNullOrEmpty(token))
            {
                response = ApiResponse.BadRequest(new List<string> { "Refresh token is required" }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            var result = await _authService.LoginWithRefreshTokenAsync(token, HttpContext.RequestAborted);
            if (result.ClearRefreshCookie)
                Response.Cookies.Delete("refreshToken", CookieOptions());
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

        [EnableRateLimiting(RateLimitPolicies.Session)]
        [HttpPost("revoke-token")]
        public async Task<IActionResult> RevokeToken()
        {
            if (!HasClientHeader())
            {
                var rejected = ApiResponse.Unauthorized(
                    new List<string> { "Missing client header." }, HttpStatusCode.Unauthorized);
                return Unauthorized(rejected);
            }

            var token = Request.Cookies["refreshToken"];
            if (!string.IsNullOrEmpty(token))
                await _authService.RevokeTokenAsync(token);

            // Always clear the cookie, even when the token behind it was already
            // expired or unknown: answering 400 first left the dead cookie in the
            // browser to be presented again on every visit. Logout is idempotent.
            Response.Cookies.Delete("refreshToken", CookieOptions());

            var response = ApiResponse.Success(null, "Token Revoked Successfully", HttpStatusCode.OK);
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
            var result = await _authService.ResetPasswordAsync(resetPasswordDTO, HttpContext.RequestAborted);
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

        private CookieOptions CookieOptions() => new()
        {
            HttpOnly = true,
            SameSite = _cookieSameSite,
            Path = "/",
            Secure = true,
        };

        private void SetRefreshTokenInCookie(string refreshToken, DateTime expires)
        {
            var cookieOptions = CookieOptions();
            cookieOptions.Expires = new DateTimeOffset(expires);
            Response.Cookies.Append("refreshToken", refreshToken, cookieOptions);
        }
    }
}
