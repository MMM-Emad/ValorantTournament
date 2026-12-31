using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using ValorantTournament.API.Middleware;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.DTOs.TicketDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    // Support tickets: one open conversation per player, answered by the
    // main admin or the admin of the linked tournament. Scope is decided in
    // the service from the caller's own rows, never from a parameter.
    [Route("api/tickets")]
    [ApiController]
    [Authorize]
    public class SupportTicketsController : ControllerBase
    {
        private readonly ISupportTicketService _tickets;
        private readonly ITournamentAdminService _tournamentAdmins;

        public SupportTicketsController(ISupportTicketService tickets, ITournamentAdminService tournamentAdmins)
        {
            _tickets = tickets;
            _tournamentAdmins = tournamentAdmins;
        }

        [HttpGet("mine")]
        public async Task<IActionResult> Mine()
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var result = await _tickets.GetMineAsync(CurrentUserId);
            return Ok(ApiResponse.Success(result));
        }

        [EnableRateLimiting(RateLimitPolicies.TicketWrite)]
        [HttpPost]
        [RequestBodySizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Create([FromForm] CreateTicketForm form)
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var result = await _tickets.CreateAsync(CurrentUserId, form, HttpContext.RequestAborted);
            return Respond(result, created: true);
        }

        [EnableRateLimiting(RateLimitPolicies.TicketWrite)]
        [HttpPost("{id:int}/reply")]
        [RequestBodySizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Reply(int id, [FromForm] ReplyTicketForm form)
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var isMainAdmin = await _tournamentAdmins.IsMainAdminAsync(CurrentUserId);
            var result = await _tickets.ReplyAsync(id, CurrentUserId, isMainAdmin, form, HttpContext.RequestAborted);
            return Respond(result);
        }

        [HttpPost("{id:int}/close")]
        public async Task<IActionResult> Close(int id)
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var isMainAdmin = await _tournamentAdmins.IsMainAdminAsync(CurrentUserId);
            var result = await _tickets.CloseAsync(id, CurrentUserId, isMainAdmin);
            return Respond(result);
        }

        // The admin queue: every ticket for a main admin, only their own
        // tournaments' for a tournament admin, 403 for anyone else.
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] string? search = null)
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var isMainAdmin = await _tournamentAdmins.IsMainAdminAsync(CurrentUserId);
            var result = await _tickets.ListForAdminAsync(CurrentUserId, isMainAdmin, page, search);
            if (!result.IsSuccess)
            {
                var forbidden = ApiResponse.Forbidden(new List<string> { result.Message });
                return StatusCode(StatusCodes.Status403Forbidden, forbidden);
            }
            return Ok(ApiResponse.Success(result));
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id)
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var isMainAdmin = await _tournamentAdmins.IsMainAdminAsync(CurrentUserId);
            var result = await _tickets.GetForAdminAsync(id, CurrentUserId, isMainAdmin);
            return Respond(result);
        }

        // Nav badge for staff; fetched once on layout load, never polled.
        [HttpGet("open-count")]
        public async Task<IActionResult> OpenCount()
        {
            if (CurrentUserId is null) return UnauthorizedResponse();
            var isMainAdmin = await _tournamentAdmins.IsMainAdminAsync(CurrentUserId);
            var result = await _tickets.OpenCountAsync(CurrentUserId, isMainAdmin);
            return Ok(ApiResponse.Success(result));
        }


        // Guest tickets: no account, for someone who cannot sign in at
        // all. The emailed secret link is the credential, the service
        // caps them at 50 open, and closing deletes the ticket outright.
        // The token travels in a header on fixed routes, never in the
        // path: paths land in proxy and access logs, headers do not.
        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.GuestTicket)]
        [HttpPost("guest")]
        [RequestBodySizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> CreateGuest([FromForm] CreateGuestTicketForm form)
        {
            var result = await _tickets.CreateGuestAsync(form, HttpContext.RequestAborted);
            return Respond(result, created: true);
        }

        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.GuestTicket)]
        [HttpGet("guest")]
        public async Task<IActionResult> GetGuest(
            [FromHeader(Name = "X-Guest-Token")] string? token)
        {
            var result = await _tickets.GetGuestAsync(token ?? string.Empty);
            return Respond(result);
        }

        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.GuestTicket)]
        [HttpPost("guest/reply")]
        [RequestBodySizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> ReplyGuest(
            [FromHeader(Name = "X-Guest-Token")] string? token, [FromForm] ReplyTicketForm form)
        {
            var result = await _tickets.ReplyGuestAsync(token ?? string.Empty, form, HttpContext.RequestAborted);
            return Respond(result);
        }

        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.GuestTicket)]
        [HttpPost("guest/close")]
        public async Task<IActionResult> CloseGuest(
            [FromHeader(Name = "X-Guest-Token")] string? token)
        {
            var result = await _tickets.CloseGuestAsync(token ?? string.Empty);
            return Respond(result);
        }

        [AllowAnonymous]
        [EnableRateLimiting(RateLimitPolicies.GuestTicket)]
        [HttpPost("guest/resend-link")]
        public async Task<IActionResult> ResendGuestLink([FromBody] ResendGuestLinkForm form)
        {
            var result = await _tickets.ResendGuestLinkAsync(form, HttpContext.RequestAborted);
            return Respond(result);
        }

        private IActionResult Respond(TicketResponseDTO result, bool created = false)
        {
            if (result.NotFound)
                return NotFound(ApiResponse.NotFound(result.Message));
            if (!result.IsSuccess)
                return BadRequest(ApiResponse.BadRequest(new List<string> { result.Message }));
            return created
                ? StatusCode(StatusCodes.Status201Created, ApiResponse.Created(result, result.Message))
                : Ok(ApiResponse.Success(result, result.Message));
        }

        private IActionResult UnauthorizedResponse() =>
            Unauthorized(ApiResponse.Unauthorized(
                new List<string> { "You are not authorized. Please log in." }));

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}
