using System.Net;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Middleware
{
    public class ExceptionHandlingMiddleware
    {
        // Every response carries this header, and a 500 quotes the same id in
        // its message, so a player can report "reference <id>" and that exact
        // request can be found in the logs. A caller may supply its own id
        // (the client, a monitor, a proxy) and it is echoed back.
        public const string CorrelationIdHeader = "X-Correlation-Id";

        // Long enough for a GUID or a proxy's trace id, short enough that the
        // header cannot be used to stuff junk into the logs.
        private const int MaxCorrelationIdLength = 64;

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
                "Team" or "TeamMember" or "TeamInvite" =>
                    "Someone else changed this team at the same time. Reload the page and try again.",
                "Tournament" =>
                    "Another admin changed this tournament while your edit was saving. Reload the page and try again.",
                _ =>
                    "Someone else changed this at the same time. Reload the page and try again."
            };
        }

        private static bool IsUniqueViolation(DbUpdateException exception) =>
            exception.InnerException is Microsoft.Data.SqlClient.SqlException sql
            && sql.Number is 2601 or 2627;

        // The Serializable transactions (revert, withdrawal, publish) can
        // deadlock under contention; SQL Server picks a victim (1205) and
        // rolls it back whole, so nothing was saved and a plain retry is
        // the right answer, not a 500. It can surface bare or wrapped in a
        // DbUpdateException depending on where it struck.
        private static bool IsDeadlock(Exception exception)
        {
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                if (current is Microsoft.Data.SqlClient.SqlException sql && sql.Number == 1205)
                    return true;
            }
            return false;
        }

        // Only a plain token is accepted from the caller: letters, digits and
        // a few separators. Anything else (spaces, control characters, a very
        // long value) is replaced with a fresh id rather than echoed into a
        // response header and the log line, where it could forge entries.
        private static string CorrelationIdFor(HttpContext context)
        {
            var supplied = context.Request.Headers[CorrelationIdHeader].ToString().Trim();

            var usable = supplied.Length is > 0 and <= MaxCorrelationIdLength
                && supplied.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

            return usable ? supplied : Guid.NewGuid().ToString("D");
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var correlationId = CorrelationIdFor(context);
            context.Items[CorrelationIdHeader] = correlationId;

            // Framework and SignalR logs key off TraceIdentifier; aligning it
            // means one id follows the request through every log line.
            context.TraceIdentifier = correlationId;

            // OnStarting, not a direct header write: it runs just before the
            // headers go out, so the id is present on success, on the error
            // body written below, and on responses later middleware replaces.
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[CorrelationIdHeader] = correlationId;
                return Task.CompletedTask;
            });

            try
            {
                await _next(context);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // The browser went away mid-request (tab closed, alt-tab
                // refresh, proxy timeout). Not a server fault: no Error
                // log, and no response write — nobody is listening.
                _logger.LogDebug(
                    "Request aborted by client {Method} {Path} CorrelationId={CorrelationId}",
                    context.Request.Method, context.Request.Path, correlationId);
                if (!context.Response.HasStarted)
                    context.Response.StatusCode = 499;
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

                    Exception deadlock when IsDeadlock(deadlock) =>
                        (HttpStatusCode.Conflict,
                         "That ran into another change at the same moment and nothing was saved. Try again."),
                    // Kestrel's own refusals (oversized body, malformed
                    // request) carry their real status; they are not 500s.
                    // 413 gets its real reason: "could not be read" sends
                    // a player with an oversized screenshot hunting for a bug
                    // that is just the size limit.
                    BadHttpRequestException badHttp when badHttp.StatusCode == 413 =>
                        (HttpStatusCode.RequestEntityTooLarge,
                         "That upload is too large. Images must be at most 2 MB."),
                    BadHttpRequestException badHttp =>
                        ((HttpStatusCode)badHttp.StatusCode, "The request could not be read."),
                    BadRequestException => (HttpStatusCode.BadRequest, ex.Message),
                    ForbiddenException => (HttpStatusCode.Forbidden, ex.Message),
                    UnauthorizedException => (HttpStatusCode.Unauthorized, ex.Message),

                    // The reference is the correlation id from the log line
                    // below: the player quotes it, the log search finds it.
                    _ => (HttpStatusCode.InternalServerError,
                        $"An unexpected error occurred. Reference: {correlationId}")
                };

                if (statusCode == HttpStatusCode.InternalServerError)
                {
                    _logger.LogError(ex,
                        "Unhandled exception {Method} {Path} CorrelationId={CorrelationId}",
                        context.Request.Method, context.Request.Path, correlationId);
                }
                else if (statusCode == HttpStatusCode.Forbidden)
                {
                    // A 403 is either a permission bug or someone probing an
                    // admin endpoint; either way it is worth a visible line.
                    // The other 4xx are expected domain answers (a conflict
                    // mid-match, a bad request) and would only add noise at
                    // Warning, so they stay at Debug.
                    _logger.LogWarning(
                        "Forbidden {Method} {Path} CorrelationId={CorrelationId}: {Message}",
                        context.Request.Method, context.Request.Path, correlationId, message);
                }
                else
                {
                    _logger.LogDebug(
                        "Domain exception {StatusCode} {Method} {Path} CorrelationId={CorrelationId}: {Message}",
                        (int)statusCode, context.Request.Method, context.Request.Path,
                        correlationId, message);
                }

                if (context.Response.HasStarted)
                {
                    // Headers (and maybe part of the body) already went out, so
                    // no error body can replace them. Rethrow and let the
                    // server abort the response instead of failing again here
                    // trying to set a status code.
                    throw;
                }

                context.Response.ContentType = "application/json";
                context.Response.StatusCode = (int)statusCode;

                var response = ApiResponse.BadRequest(new List<string> { message }, statusCode);
                await context.Response.WriteAsJsonAsync(response);
            }
        }
    }
}
