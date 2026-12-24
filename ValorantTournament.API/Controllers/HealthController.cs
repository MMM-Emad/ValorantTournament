using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services;

namespace ValorantTournament.API.Controllers
{
    // GET /health — the uptime monitor's endpoint (see OPS.md). Anonymous on
    // purpose: a monitor has no account, and the body carries nothing worth
    // protecting, just up/degraded plus whether the database answered.
    //
    // DisableRateLimiting opts this endpoint out of the global per-IP limiter
    // too, not only the named policies: a monitor polling from one address
    // must never be throttled into looking like an outage.
    [ApiController]
    [Route("health")]
    [AllowAnonymous]
    [DisableRateLimiting]
    public class HealthController : ControllerBase
    {
        private readonly AppDbContext _db;

        public HealthController(AppDbContext db)
        {
            _db = db;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var result = await DatabaseHealthCheck.EvaluateAsync(
                token => _db.Database.CanConnectAsync(token),
                cancellationToken: HttpContext.RequestAborted);

            // Not wrapped in ApiResponse: monitors match on the status code
            // and a keyword in the body, so keep the body flat and stable.
            return StatusCode(result.HttpStatusCode, new
            {
                status = result.Status,
                database = result.Database,
                utc = result.Utc
            });
        }
    }
}
