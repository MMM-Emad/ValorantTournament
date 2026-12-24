using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ValorantTournament.Infrastructure.Services;

namespace ValorantTournament.API.Controllers
{
    // GET /health — the uptime monitor's endpoint (see OPS.md). Anonymous on
    // purpose: a monitor has no account, and the body carries nothing worth
    // protecting, just up/degraded plus whether the database answered.
    //
    // DisableRateLimiting opts this endpoint out of the global per-IP limiter
    // too, not only the named policies: a monitor polling from one address
    // must never be throttled into looking like an outage. What keeps that
    // safe is CachedDatabaseHealthCheck: the database is actually probed at
    // most once per cache TTL, however hard this endpoint is hit.
    [ApiController]
    [Route("health")]
    [AllowAnonymous]
    [DisableRateLimiting]
    public class HealthController : ControllerBase
    {
        private readonly CachedDatabaseHealthCheck _health;

        public HealthController(CachedDatabaseHealthCheck health)
        {
            _health = health;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            HealthCheckResult result;
            try
            {
                result = await _health.GetAsync(HttpContext.RequestAborted);
            }
            catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
            {
                // This caller hung up; the shared evaluation carries on for
                // everyone else. Nobody will read this response — returning
                // one just keeps a disconnect out of the error log.
                result = new HealthCheckResult(false, "degraded", "unreachable", DateTime.UtcNow);
            }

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
