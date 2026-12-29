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

        // Refreshing or revoking a session cookie.
        public const string Session = "session";

        // Joining a team by code, and inviting a player.
        public const string TeamWrite = "team-write";

        // Posting a message or a screenshot into a match room. Every one of these can
        // carry a 10MB image to Cloudinary, so it gets its own budget.
        public const string ChatUpload = "chat-upload";

        // Opening or replying to a support ticket. Each can carry a
        // screenshot to Cloudinary, like chat, but support is not a
        // conversation at chat speed.
        public const string TicketWrite = "ticket-write";

        // Anonymous guest tickets. Keyed by IP only, hourly, with a
        // per-endpoint budget: attaching a JWT must not multiply it.
        public const string GuestTicket = "guest-ticket";
    }

    public static class ApiRateLimiting
    {
        // A room of players can sit behind one public IP, so the global budget has to be
        // roomy. 600 a minute is 10 a second: a page load plus a few React Query refetches
        // never comes close, and a loop still cannot hammer the API.
        private const int GlobalPermitsPerMinute = 600;

        // 30 a minute per IP per endpoint: a team, or a whole cyber cafe, can sit
        // behind one NAT address on match day, and the per-account login delay
        // and OTP budgets are the real guessing brakes. Counted per endpoint on
        // purpose: burning the reset-password limit must not lock the same
        // player out of login. Authenticated endpoints (change password, email
        // change) count per player instead, so one stolen token cannot guess
        // against the shared network budget either.
        private const int AuthPermitsPerMinute = 30;

        // Refresh is chatty by design (tabs, SignalR reconnects, one retry), so
        // the budget is roomy; it exists to stop a loop, not a player.
        private const int SessionPermitsPerMinute = 60;

        // 20 a minute per player for team writes. The join code is 8 characters, so this is
        // what stops a loop from walking the code space.
        private const int TeamWritePermitsPerMinute = 20;

        // 50 a minute per player in a match room: fast enough for a heated
        // post-match argument, still far below the global budget for a loop.
        private const int ChatUploadPermitsPerMinute = 50;

        // 20 a minute per player: plenty for a support thread, far below a loop.
        private const int TicketWritePermitsPerMinute = 20;

        // Guest tickets per IP per hour. Create is the tight one: the
        // whole guest queue holds 50, so 10/hour from one address cannot
        // fill it in minutes, while a cafe of locked-out players behind
        // one NAT still gets a handful. The limit counts failed attempts
        // too (validation, already-open ticket, full queue), so it stays
        // roomy enough for a guest fixing form mistakes. Resend and
        // close get 10 (closing
        // your own ticket is one request; a loop needs creates too),
        // replies 30 (screenshot uploads), reads 120.
        private const int GuestCreatePermitsPerHour = 10;
        private const int GuestResendPermitsPerHour = 10;
        private const int GuestClosePermitsPerHour = 10;
        private const int GuestReplyPermitsPerHour = 30;
        private const int GuestReadPermitsPerHour = 120;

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
                        "auth:" + AuthKey(context) + ":" + NormalizedPath(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = AuthPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

                options.AddPolicy(RateLimitPolicies.Session, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "session:" + ClientIp(context) + ":" + NormalizedPath(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = SessionPermitsPerMinute,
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

                // Per player, like chat uploads.
                options.AddPolicy(RateLimitPolicies.TicketWrite, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "ticket-write:" + ClientKey(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = TicketWritePermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

                // IP only, never ClientKey: a guest endpoint has no
                // account to key on, and keying by an attached JWT let
                // one address multiply its budget with spare accounts.
                options.AddPolicy(RateLimitPolicies.GuestTicket, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "guest-ticket:ip:" + ClientIp(context) + ":"
                            + context.Request.Method + ":" + NormalizedPath(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = GuestPermitLimit(context),
                            Window = TimeSpan.FromHours(1),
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
                RateLimitPolicies.Auth => "Too many attempts. Wait a minute and try again.",
                RateLimitPolicies.Session => "Too many session requests. Wait a minute and try again.",
                RateLimitPolicies.TeamWrite => "Too many team actions. Wait a minute and try again.",
                RateLimitPolicies.ChatUpload => "Too many messages at once. Wait a minute and try again.",
                RateLimitPolicies.TicketWrite => "Too many ticket messages at once. Wait a minute and try again.",
                RateLimitPolicies.GuestTicket => "Too many guest ticket requests from this network. Wait a while and try again.",
                _ => "Too many requests from this network. Wait a minute and try again."
            };
        }

        // The anonymous auth endpoints count by IP no matter what token the
        // caller attaches: keying them by account let a caller rotate spam
        // accounts (or one JWT) and walk the per-IP budget up to the global
        // one. The authenticated profile endpoints keep per-player keys.
        private static string AuthKey(HttpContext context)
        {
            var path = NormalizedPath(context);
            var anonymous = path.StartsWith("/api/auth/", StringComparison.Ordinal)
                && !path.Equals("/api/auth/add-admin", StringComparison.Ordinal);
            return anonymous ? "ip:" + ClientIp(context) : ClientKey(context);
        }

        private static int GuestPermitLimit(HttpContext context)
        {
            var path = NormalizedPath(context);
            if (path.EndsWith("/resend-link", StringComparison.Ordinal))
                return GuestResendPermitsPerHour;
            if (path.EndsWith("/close", StringComparison.Ordinal))
                return GuestClosePermitsPerHour;
            if (path.EndsWith("/reply", StringComparison.Ordinal))
                return GuestReplyPermitsPerHour;
            return HttpMethods.IsGet(context.Request.Method)
                ? GuestReadPermitsPerHour
                : GuestCreatePermitsPerHour;
        }

        private static string NormalizedPath(HttpContext context) =>
            (context.Request.Path.Value ?? string.Empty).TrimEnd('/').ToLowerInvariant();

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
