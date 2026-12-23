using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.RateLimiting
{
    // Names used by [EnableRateLimiting] on the controllers.
    public static class RateLimitPolicies
    {
        // Anything a stranger can guess at: login, register, forgot password, reset password.
        public const string Auth = "auth";

        // Joining a team by code, and inviting a player.
        public const string TeamWrite = "team-write";

        // Posting a message or a screenshot into a match room. Every one of these can
        // carry a 10MB image to Cloudinary, so it gets its own budget.
        public const string ChatUpload = "chat-upload";
    }

    public static class ApiRateLimiting
    {
        // A room of players can sit behind one public IP, so the global budget has to be
        // roomy. 600 a minute is 10 a second: a page load plus a few React Query refetches
        // never comes close, and a loop still cannot hammer the API.
        private const int GlobalPermitsPerMinute = 600;

        // 10 a minute per IP per endpoint. Counted per endpoint on purpose: burning the
        // reset-password limit must not lock the same player out of login.
        private const int AuthPermitsPerMinute = 10;

        // 20 a minute per player for team writes. The join code is 8 characters, so this is
        // what stops a loop from walking the code space.
        private const int TeamWritePermitsPerMinute = 20;

        // 10 a minute per player in a match room. A map needs a screenshot or two, so
        // this is roomy for play and far below the global budget for a loop.
        private const int ChatUploadPermitsPerMinute = 10;

        private static readonly TimeSpan WindowLength = TimeSpan.FromMinutes(1);

        public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
        {
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                // Every request, signed in or not, by client IP.
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "global:" + ClientIp(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = GlobalPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

                // One bucket per endpoint: the request path is part of the key.
                options.AddPolicy(RateLimitPolicies.Auth, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "auth:" + ClientIp(context) + ":" + (context.Request.Path.Value ?? string.Empty).ToLowerInvariant(),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = AuthPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

                // Per player; an anonymous caller falls back to its IP.
                options.AddPolicy(RateLimitPolicies.TeamWrite, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "team-write:" + ClientKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = TeamWritePermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

                // Per player, so one captain cannot burn the room's budget for the other.
                options.AddPolicy(RateLimitPolicies.ChatUpload, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "chat-upload:" + ClientKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = ChatUploadPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

                options.OnRejected = async (rejected, cancellationToken) =>
                {
                    var context = rejected.HttpContext;

                    // A fixed window reports how much of it is left.
                    var retryAfter = WindowLength;
                    if (rejected.Lease is not null &&
                        rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var leaseWindow))
                    {
                        retryAfter = leaseWindow;
                    }

                    var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));

                    context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    context.Response.Headers.RetryAfter = seconds.ToString();

                    var response = ApiResponse.BadRequest(
                        new List<string> { MessageFor(context) },
                        HttpStatusCode.TooManyRequests);

                    await context.Response.WriteAsJsonAsync(response, cancellationToken);
                };
            });

            return services;
        }

        // The endpoint's own policy picks the wording; anything else came from the global limiter.
        private static string MessageFor(HttpContext context)
        {
            var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;

            return policy switch
            {
                RateLimitPolicies.Auth => "Too many attempts from this network. Wait a minute and try again.",
                RateLimitPolicies.TeamWrite => "Too many team actions. Wait a minute and try again.",
                RateLimitPolicies.ChatUpload => "Too many messages at once. Wait a minute and try again.",
                _ => "Too many requests from this network. Wait a minute and try again."
            };
        }

        private static string ClientKey(HttpContext context)
        {
            var userId = context.User?.FindFirstValue("uid")
                ?? context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? context.User?.FindFirstValue("sub")
                ?? context.User?.FindFirstValue("nameid");

            return string.IsNullOrEmpty(userId) ? "ip:" + ClientIp(context) : "user:" + userId;
        }

        private static string ClientIp(HttpContext context)
        {
            var ip = context.Connection.RemoteIpAddress;

            if (ip is null)
                return "unknown";

            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            return ip.ToString();
        }
    }
}
