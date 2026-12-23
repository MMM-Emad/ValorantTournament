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
                    // write. Telling them to reload is the honest answer, and the retry is theirs.
                    DbUpdateConcurrencyException => (HttpStatusCode.Conflict,
                        "Someone else changed this at the same time. Reload the page and try again."),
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
