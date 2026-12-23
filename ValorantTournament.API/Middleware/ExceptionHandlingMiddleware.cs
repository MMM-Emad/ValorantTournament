using System.Net;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Middleware
{
    public class ExceptionHandlingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ExceptionHandlingMiddleware> _logger;

        public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        // The entity in the failed write is the most useful thing we know: it tells the person
        // whether the match, the veto or the team moved under them, and what to reload.
        private static string ConcurrencyMessage(DbUpdateConcurrencyException exception)
        {
            var entity = exception.Entries
                .Select(entry => entry.Metadata.ClrType.Name)
                .FirstOrDefault();

            return entity switch
            {
                "Match" or "MatchMap" =>
                    "Another admin changed this match while your entry was saving. Reload the match to see the current state, then enter the result again.",
                "VetoSession" or "VetoStep" =>
                    "Someone else acted on this veto step at the same time. Reload the veto to see the current step.",
                "Team" or "TeamMember" =>
                    "Someone else changed this team at the same time. Reload the page and try again.",
                _ =>
                    "Someone else changed this at the same time. Reload the page and try again."
            };
        }

        private static bool IsUniqueViolation(DbUpdateException exception) =>
            exception.InnerException is Microsoft.Data.SqlClient.SqlException sql
            && sql.Number is 2601 or 2627;

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (Exception ex)
            {
                var (statusCode, message) = ex switch
                {
                    NotFoundException => (HttpStatusCode.NotFound, ex.Message),
                    ConflictException => (HttpStatusCode.Conflict, ex.Message),

                    // A RowVersion clash: somebody changed the same row between our read and our
                    // write. The message names the thing that moved, because "someone else changed
                    // this" on a score entry reads as if the score was wrong.
                    DbUpdateConcurrencyException concurrency => (HttpStatusCode.Conflict,
                        ConcurrencyMessage(concurrency)),

                    // A unique index lost a race the checks could not see: the same
                    // slug, invite or roster slot taken between our read and write.
                    // That is a conflict to retry, not a server fault.
                    DbUpdateException update when IsUniqueViolation(update) =>
                        (HttpStatusCode.Conflict,
                         "Someone else just took that. Reload the page and try again."),
                    BadRequestException => (HttpStatusCode.BadRequest, ex.Message),
                    ForbiddenException => (HttpStatusCode.Forbidden, ex.Message),
                    UnauthorizedException => (HttpStatusCode.Unauthorized, ex.Message),
                    _ => (HttpStatusCode.InternalServerError, $"An unexpected error occurred.")
                };

                if (statusCode == HttpStatusCode.InternalServerError)
                    _logger.LogError(ex, "Unhandled exception on {Path}", context.Request.Path);

                context.Response.ContentType = "application/json";
                context.Response.StatusCode = (int)statusCode;

                var response = ApiResponse.BadRequest(new List<string> { message }, statusCode);
                await context.Response.WriteAsJsonAsync(response);
            }
        }
    }
}
