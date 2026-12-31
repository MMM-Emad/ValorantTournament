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
        // Login and register: a whole cafe signs in from one IP before a
        // match, so these get a roomy per-IP budget; the per-(account, IP)
        // login delay is the guessing brake.
        public const string AuthEntry = "auth-entry";

        // Anything a stranger can guess at with an OTP: forgot password,
        // reset password, and the authenticated profile endpoints.
        public const string Auth = "auth";

        // Refreshing or revoking a session cookie.
        public const string Session = "session";

        // Joining a team by code, and inviting a player.
        public const string TeamWrite = "team-write";

        // Posting a message or a screenshot into a match room: 50
        // messages a minute per player, with screenshots additionally
        // capped at 10 a minute inside that (each is a Cloudinary
        // upload; text is not). ChatImageBucketMiddleware tells the
        // policy which kind a post is before model binding.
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
        // Egyptian CGNAT and gaming cafes put 50-100 players behind one
        // public IP, so an IP-only global budget 429s real players at
        // round-open. Signed-in traffic partitions by account instead:
        // 240 a minute per player is far above a page load plus refetches,
        // and a loop still cannot hammer the API. Anonymous spectators
        // stay per IP but roomy: 100 viewers opening the bracket at
        // ~13 requests each is ~1,300, under the 1,800 budget.
        private const int GlobalUserPermitsPerMinute = 240;
        private const int GlobalAnonymousPermitsPerMinute = 1800;

        // 30 a minute per IP per endpoint: a team, or a whole cyber cafe, can sit
        // behind one NAT address on match day, and the per-account login delay
        // and OTP budgets are the real guessing brakes. Counted per endpoint on
        // purpose: burning the reset-password limit must not lock the same
        // player out of login. Authenticated endpoints (change password, email
        // change) count per player instead, so one stolen token cannot guess
        // against the shared network budget either.
        private const int AuthPermitsPerMinute = 30;

        // Login/register per IP per endpoint. 150 a minute lets a cafe of
        // 100 players sign in inside one window; password guessing is
        // already braked per (account, IP) by the progressive login delay,
        // and register creates accounts, it does not guess at existing ones.
        private const int AuthEntryPermitsPerMinute = 150;

        // Login only, on top of the per-IP budget: 10 a minute per
        // (account, IP). The progressive delay already brakes guessing
        // at one account, but 150/min per IP left credential stuffing
        // across many accounts roomy; this caps each account's share
        // without touching the cafe case, where every player signs in
        // to a different account. Keyed by IP as well as account, so an
        // attacker cannot spend the owner's own bucket from elsewhere.
        private const int LoginAccountPermitsPerMinute = 10;

        // Register daily ceiling per IP, on top of 150/minute: a cafe
        // registering a whole tournament in a day fits, one address
        // minting throwaway accounts to burn mail quota does not.
        private const int RegisterPermitsPerDay = 200;

        // Refresh is chatty by design (tabs, SignalR reconnects, one retry),
        // and every player behind one cafe/CGNAT IP refreshes on the same
        // token-expiry rhythm: 300 a minute per IP with a short queue lets
        // 100 players renew inside one window instead of the 61st falling
        // into a 401/429 logout loop. It exists to stop a loop, not a cafe.
        private const int SessionPermitsPerMinute = 300;

        // 20 a minute per player for team writes. The join code is 8 characters, so this is
        // what stops a loop from walking the code space.
        private const int TeamWritePermitsPerMinute = 20;

        // 50 a minute per player in a match room: fast enough for a heated
        // post-match argument, still far below the global budget for a loop.
        private const int ChatUploadPermitsPerMinute = 50;

        // 10 screenshots a minute per player, on top of the message
        // budget: a result screenshot per map plus retries fits easily,
        // while a loop cannot push 50 Cloudinary uploads a minute.
        // The room also caps captains at 15 screenshots each / 30 a
        // room in MatchChatService (admin exempt).
        private const int ChatImagePermitsPerMinute = 10;

        // 40 image uploads an hour per IP across chat and support
        // tickets together. Per-account caps do not bind throwaway
        // accounts (registration needs no email confirmation), so
        // this is the bound one address cannot multiply: at the 2 MB
        // server cap it is at most ~80 MB an hour into Cloudinary
        // from one IP, against a 25-credit monthly free tier. A cafe
        // of real captains posting result screenshots fits: a round
        // of BO3s is a handful of screenshots per team, not 40.
        private const int ImageUploadPermitsPerHourPerIp = 40;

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

                // Signed-in requests partition by account (UseRateLimiter
                // runs after UseAuthentication, so the claims are there);
                // anonymous spectators partition by IP with a roomy budget.
                // Sliding windows with a short queue smooth the round-open
                // burst instead of rejecting it at a fixed-window edge.
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    var userId = UserId(context);
                    return userId is not null
                        ? RateLimitPartition.GetSlidingWindowLimiter(
                            "global:user:" + userId,
                            _ => new SlidingWindowRateLimiterOptions
                            {
                                PermitLimit = GlobalUserPermitsPerMinute,
                                Window = WindowLength,
                                SegmentsPerWindow = 6,
                                QueueLimit = 20,
                                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                            })
                        : RateLimitPartition.GetSlidingWindowLimiter(
                            "global:ip:" + ClientIp(context),
                            _ => new SlidingWindowRateLimiterOptions
                            {
                                PermitLimit = GlobalAnonymousPermitsPerMinute,
                                Window = WindowLength,
                                SegmentsPerWindow = 6,
                                QueueLimit = 20,
                                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                            });
                });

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

                // One bucket per endpoint, per IP, roomy for shared NAT.
                // Login additionally chains the per-(account, IP) bucket
                // LoginAccountBucketMiddleware captured -- the account
                // hash, or the shared "unparsed" key for a body it
                // could not extract an email from; both must grant, so
                // stuffing hits the account cap while a cafe of
                // distinct accounts only ever sees the IP budget.
                // Register never carries the account key.
                options.AddPolicy(RateLimitPolicies.AuthEntry, context =>
                {
                    if (context.Items.TryGetValue(
                            LoginAccountBucketMiddleware.AccountKeyItem, out var account)
                        && account is string accountKey)
                    {
                        var ipKey = "auth-entry:ip:" + ClientIp(context)
                            + ":" + NormalizedPath(context);
                        var accountBucketKey = "login-account:ip:"
                            + ClientIp(context) + ":" + accountKey;
                        return RateLimitPartition.Get(
                            "auth-entry-chained:" + accountBucketKey,
                            _ => new SharedChainedLimiter(
                                LoginChainedLimiter, (ipKey, accountBucketKey, string.Empty)));
                    }

                    var ipOnlyKey = "auth-entry:ip:" + ClientIp(context)
                        + ":" + NormalizedPath(context);
                    if (NormalizedPath(context).EndsWith(
                            "/register", StringComparison.Ordinal))
                    {
                        var dayKey = "register-day:ip:" + ClientIp(context);
                        return RateLimitPartition.Get(
                            "register-chained:" + dayKey,
                            _ => new SharedChainedLimiter(
                                RegisterChainedLimiter, (ipOnlyKey, dayKey, string.Empty)));
                    }
                    // Same shared limiter the chained login path uses, so
                    // malformed-body logins count against the very same
                    // per-IP partitions, not a twin counter.
                    return RateLimitPartition.Get(
                        ipOnlyKey,
                        _ => new SharedChainedLimiter(
                            AuthEntryIpLimiter, (ipOnlyKey, string.Empty, string.Empty)));
                });

                options.AddPolicy(RateLimitPolicies.Session, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        "session:" + ClientIp(context) + ":" + NormalizedPath(context),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = SessionPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 30,
                            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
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

                // Per player, so one captain cannot burn the room's
                // budget for the other. A post carrying a screenshot
                // chains the tighter image bucket onto the same message
                // bucket text posts count against, so both budgets must
                // grant and neither has a twin counter — the auth-entry
                // shape above. The chained partition key carries the
                // client IP as well as the player: the middleware
                // caches the partition's limiter by that key and the
                // factory captures this request's per-IP image bucket,
                // so a player-only key charged every later screenshot
                // from another address to the first address's bucket
                // (and left the new address's bucket unspent). The
                // inner message/image buckets still key by player
                // alone, so those budgets stay shared across addresses.
                options.AddPolicy(RateLimitPolicies.ChatUpload, context =>
                {
                    var messageKey = "chat-upload:" + ClientKey(context);
                    if (context.Items.ContainsKey(ChatImageBucketMiddleware.HasImageItem))
                    {
                        var imageKey = "chat-image:" + ClientKey(context);
                        return RateLimitPartition.Get(
                            "chat-chained:" + imageKey + ":ip:" + ClientIp(context),
                            _ => new SharedChainedLimiter(
                                ChatChainedLimiter,
                                (messageKey, imageKey, ImageIpKey(context))));
                    }

                    return RateLimitPartition.Get(
                        messageKey,
                        _ => new SharedChainedLimiter(
                            ChatMessageLimiter, (messageKey, string.Empty, string.Empty)));
                });

                // Per player, like chat uploads. A post carrying a
                // screenshot additionally chains the shared per-IP
                // image bucket (ChatImageBucketMiddleware flags it),
                // so throwaway accounts cannot multiply uploads. The
                // chained partition key carries the client IP for
                // the same reason as chat-chained above: a
                // player-only key froze the first address's image
                // bucket into the cached partition.
                options.AddPolicy(RateLimitPolicies.TicketWrite, context =>
                {
                    var ticketKey = "ticket-write:" + ClientKey(context);
                    if (context.Items.ContainsKey(ChatImageBucketMiddleware.HasImageItem))
                    {
                        return RateLimitPartition.Get(
                            "ticket-chained:" + ticketKey + ":ip:" + ClientIp(context),
                            _ => new SharedChainedLimiter(
                                TicketChainedLimiter,
                                (ticketKey, string.Empty, ImageIpKey(context))));
                    }

                    return RateLimitPartition.Get(
                        ticketKey,
                        _ => new SharedChainedLimiter(
                            TicketWriteLimiter,
                            (ticketKey, string.Empty, string.Empty)));
                });

                // IP only, never ClientKey: a guest endpoint has no
                // account to key on, and keying by an attached JWT let
                // one address multiply its budget with spare accounts.
                options.AddPolicy(RateLimitPolicies.GuestTicket, context =>
                {
                    var guestKey = "guest-ticket:ip:" + ClientIp(context) + ":"
                        + context.Request.Method + ":" + NormalizedPath(context);
                    // Guest screenshots count against the same per-IP
                    // image bucket as chat/ticket uploads.
                    if (context.Items.ContainsKey(ChatImageBucketMiddleware.HasImageItem))
                    {
                        return RateLimitPartition.Get(
                            "guest-chained:" + guestKey,
                            _ => new SharedChainedLimiter(
                                GuestChainedLimiter,
                                (guestKey, string.Empty, ImageIpKey(context))));
                    }

                    return RateLimitPartition.Get(
                        guestKey,
                        _ => new SharedChainedLimiter(
                            GuestTicketLimiter,
                            (guestKey, string.Empty, string.Empty)));
                });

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
                RateLimitPolicies.AuthEntry => "Too many attempts. Wait a minute and try again.",
                RateLimitPolicies.Auth => "Too many attempts. Wait a minute and try again.",
                RateLimitPolicies.Session => "Too many session requests. Wait a minute and try again.",
                RateLimitPolicies.TeamWrite => "Too many team actions. Wait a minute and try again.",
                RateLimitPolicies.ChatUpload => context.Items.ContainsKey(
                        ChatImageBucketMiddleware.HasImageItem)
                    ? "Too many screenshots at once. Wait a minute and try again."
                    : "Too many messages at once. Wait a minute and try again.",
                RateLimitPolicies.TicketWrite => context.Items.ContainsKey(
                        ChatImageBucketMiddleware.HasImageItem)
                    ? "Too many screenshots from this network. Wait a while and try again."
                    : "Too many ticket messages at once. Wait a minute and try again.",
                RateLimitPolicies.GuestTicket => context.Items.ContainsKey(
                        ChatImageBucketMiddleware.HasImageItem)
                    ? "Too many screenshots from this network. Wait a while and try again."
                    : "Too many guest ticket requests from this network. Wait a while and try again.",
                _ => "Too many requests from this network. Wait a minute and try again."
            };
        }

        // The anonymous auth endpoints count by IP no matter what token the
        // caller attaches: keying them by account let a caller rotate spam
        // accounts (or one JWT) and walk the per-IP budget up. The
        // authenticated profile endpoints keep per-player keys.
        private static string AuthKey(HttpContext context)
        {
            var path = NormalizedPath(context);
            var anonymous = path.StartsWith("/api/auth/", StringComparison.Ordinal)
                && !path.Equals("/api/auth/add-admin", StringComparison.Ordinal);
            return anonymous ? "ip:" + ClientIp(context) : ClientKey(context);
        }


        private static string NormalizedPath(HttpContext context) =>
            (context.Request.Path.Value ?? string.Empty).TrimEnd('/').ToLowerInvariant();

        private static string? UserId(HttpContext context)
        {
            var userId = context.User?.FindFirstValue("uid")
                ?? context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? context.User?.FindFirstValue("sub")
                ?? context.User?.FindFirstValue("nameid");

            return string.IsNullOrEmpty(userId) ? null : userId;
        }

        private static string ClientKey(HttpContext context)
        {
            var userId = UserId(context);
            return userId is null ? "ip:" + ClientIp(context) : "user:" + userId;
        }

        private static string ImageIpKey(HttpContext context) =>
            "image-upload:ip:" + ClientIp(context);

        // Shared partitioned limiters behind the auth-entry policy.
        // Static because the policy hands out partitions of these very
        // instances: login's chained limiter and register's plain one
        // must count against the same per-IP partitions. The resource
        // is the pair of partition keys, computed by the policy from
        // the live request; the limiters themselves never see an
        // HttpContext, so a cached partition cannot go stale.
        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            AuthEntryIpLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.PrimaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = AuthEntryPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            LoginAccountLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.SecondaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = LoginAccountPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            LoginChainedLimiter =
                PartitionedRateLimiter.CreateChained(AuthEntryIpLimiter, LoginAccountLimiter);

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            RegisterDailyLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.SecondaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = RegisterPermitsPerDay,
                            Window = TimeSpan.FromDays(1),
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            RegisterChainedLimiter =
                PartitionedRateLimiter.CreateChained(AuthEntryIpLimiter, RegisterDailyLimiter);

        // The same shared shape for chat: the message bucket every post
        // counts against, plus the image bucket screenshot posts chain
        // on. The tuple's second key is the image partition.
        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            ChatMessageLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.PrimaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = ChatUploadPermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            ChatImageLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.SecondaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = ChatImagePermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

        // The shared per-IP image bucket every screenshot post counts
        // against, whichever surface it came through.
        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            ImageIpLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.ImageIpKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = ImageUploadPermitsPerHourPerIp,
                            Window = TimeSpan.FromHours(1),
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            ChatChainedLimiter =
                PartitionedRateLimiter.CreateChained(
                    ChatMessageLimiter, ChatImageLimiter, ImageIpLimiter);

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            TicketWriteLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.PrimaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = TicketWritePermitsPerMinute,
                            Window = WindowLength,
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            TicketChainedLimiter =
                PartitionedRateLimiter.CreateChained(TicketWriteLimiter, ImageIpLimiter);

        // Guest budgets differ per endpoint, so the permit limit rides
        // in the partition key's suffix (the policy builds the key
        // from method+path, and the limit is read back from the same two):
        // each endpoint key gets its own partition with its own limit,
        // exactly as the unchained policy did.
        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            GuestTicketLimiter =
                PartitionedRateLimiter.Create<(string PrimaryKey, string SecondaryKey, string ImageIpKey), string>(
                    resource => RateLimitPartition.GetFixedWindowLimiter(
                        resource.PrimaryKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = GuestPermitLimitForKey(resource.PrimaryKey),
                            Window = TimeSpan.FromHours(1),
                            QueueLimit = 0
                        }));

        private static readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)>
            GuestChainedLimiter =
                PartitionedRateLimiter.CreateChained(GuestTicketLimiter, ImageIpLimiter);

        private static int GuestPermitLimitForKey(string guestKey)
        {
            if (guestKey.EndsWith("/resend-link", StringComparison.Ordinal))
                return GuestResendPermitsPerHour;
            if (guestKey.EndsWith("/close", StringComparison.Ordinal))
                return GuestClosePermitsPerHour;
            if (guestKey.EndsWith("/reply", StringComparison.Ordinal))
                return GuestReplyPermitsPerHour;
            return guestKey.Contains(":GET:", StringComparison.Ordinal)
                ? GuestReadPermitsPerHour
                : GuestCreatePermitsPerHour;
        }

        // Delegates to a shared partitioned limiter without owning it:
        // the rate-limiting middleware disposes partition limiters when
        // they idle out, and that must not dispose the shared inner
        // limiters every other partition still counts against.
        private sealed class SharedChainedLimiter : RateLimiter
        {
            private readonly PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)> _inner;
            private readonly (string PrimaryKey, string SecondaryKey, string ImageIpKey) _resource;

            public SharedChainedLimiter(
                PartitionedRateLimiter<(string PrimaryKey, string SecondaryKey, string ImageIpKey)> inner,
                (string PrimaryKey, string SecondaryKey, string ImageIpKey) resource)
            {
                _inner = inner;
                _resource = resource;
            }

            // The middleware's partitioned limiter evicts a partition
            // once its limiter reports idle for over ~10 seconds, and
            // a null here meant never: one wrapper per (IP, email)
            // login pair accumulated for the life of the process, so
            // random-email logins at the 150/min IP cap added ~150
            // entries a minute all tournament day. The wrapper holds
            // no permits of its own (the counts live in the shared
            // inner partitions, which replenish and idle out on
            // their own), so reporting time since last use is safe:
            // eviction only drops this delegating shell, and the
            // next login for the same pair recreates it against the
            // same inner buckets.
            private long _lastUsedTick = Environment.TickCount64;

            public override TimeSpan? IdleDuration =>
                TimeSpan.FromMilliseconds(
                    Environment.TickCount64 - Interlocked.Read(ref _lastUsedTick));

            public override RateLimiterStatistics? GetStatistics() => _inner.GetStatistics(_resource);

            protected override RateLimitLease AttemptAcquireCore(int permitCount)
            {
                Interlocked.Exchange(ref _lastUsedTick, Environment.TickCount64);
                return _inner.AttemptAcquire(_resource, permitCount);
            }

            protected override ValueTask<RateLimitLease> AcquireAsyncCore(
                int permitCount, CancellationToken cancellationToken)
            {
                Interlocked.Exchange(ref _lastUsedTick, Environment.TickCount64);
                return _inner.AcquireAsync(_resource, permitCount, cancellationToken);
            }

            protected override void Dispose(bool disposing)
            {
                // Shared inner limiter outlives this partition wrapper.
            }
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
