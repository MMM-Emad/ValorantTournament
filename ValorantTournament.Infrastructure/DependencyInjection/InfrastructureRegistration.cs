using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Text.Json;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.AuthenticationInterfaces;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services;
using ValorantTournament.Infrastructure.Services.AuthenticationServices;
using ValorantTournament.Infrastructure.Services.EmailVerficationServices;
using ValorantTournament.Infrastructure.Services.EntitiesServices;
using ValorantTournament.Infrastructure.Settings;

namespace ValorantTournament.Infrastructure.DependencyInjection
{
    public static class InfrastructureRegistration
    {
        public static IServiceCollection InfrastructureConfiguration(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment env)
        {
            var ConnectionString = configuration.GetConnectionString("ValorantTournamentDb");
            // Pooled: at the 1,000-viewer scale a fresh context (and its
            // change tracker / service-provider plumbing) per request is
            // pure allocation churn; the pool hands back a reset one.
            // 256 covers the request concurrency this single instance
            // sees without pinning unbounded state. CommandTimeout 20s
            // (down from the 30s SqlClient default): a query still
            // running at 20s is stuck behind a lock or a bad plan, and
            // failing it frees the connection for the crowd instead of
            // queueing behind it. Deliberately NO EnableRetryOnFailure:
            // the codebase owns its transactions and applocks explicitly
            // (registration / map-pool / chat scopes), and EF's retrying
            // execution strategy refuses user-initiated transactions
            // outside its own wrapper — it would break those scopes,
            // not harden them. Deadlock retries stay targeted (ticket
            // delete, replies) where the retry is provably safe.
            // AppDbContext clears its custom pending-bump flag on
            // Dispose, which is the pool-return path.
            services.AddDbContextPool<AppDbContext>(options =>
            {
                options.UseSqlServer(ConnectionString,
                    sql => sql.CommandTimeout(20));
                // On the pooled options, not in OnConfiguring:
                // pooling throws if OnConfiguring modifies options.
                // This is the public-read-cache commit flush (see
                // AppDbContext); without it a transactional write
                // would never evict the cache.
                options.AddInterceptors(AppDbContext.PublicBumpInterceptor);
            }, poolSize: 256);

            services
                .AddIdentity<AppUser, IdentityRole>(options =>
                {
                    // Explicit rather than inherited defaults, so the policy the site
                    // actually enforces can be read in one place.
                    // Without this Identity neither validates the email format
                    // nor refuses a duplicate, and two parallel registrations
                    // could leave FindByEmailAsync throwing on every login.
                    options.User.RequireUniqueEmail = true;
                    options.Password.RequiredLength = 8;
                    options.Password.RequireDigit = true;
                    options.Password.RequireUppercase = true;
                    options.Password.RequireLowercase = true;
                    options.Password.RequireNonAlphanumeric = true;

                    // Deliberately no lockout: it lets anyone who knows an email lock
                    // the owner out, timed for a match. AuthService.LoginAsync slows
                    // guessing down with a progressive delay instead.
                    options.Lockout.AllowedForNewUsers = false;
                })
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();

            services.AddMemoryCache();

            // Issuer and audience are validated now, so a missing JWT section would
            // 401 every protected request with nothing in the logs pointing at the
            // cause. Fail at startup and name the missing keys instead.
            var missingJwt = new[] { "Key", "Issuer", "Audience" }
                .Where(key => string.IsNullOrWhiteSpace(configuration[$"JWT:{key}"]))
                .ToList();
            // A missing duration binds as 0, so every token would expire the moment
            // it is issued and fail lifetime validation: the same silent 401.
            if (!int.TryParse(configuration["JWT:DurationInMinutes"], out var duration) || duration <= 0)
                missingJwt.Add("DurationInMinutes (must be a positive number)");
            if (missingJwt.Count > 0)
                throw new InvalidOperationException(
                    $"Missing JWT configuration: {string.Join(", ", missingJwt.Select(k => $"JWT:{k}"))}. Set them in user secrets or environment variables.");

            // HS256 with a short key is brute-forceable offline from any
            // captured token; refuse to start rather than sign with it.
            if (Encoding.UTF8.GetByteCount(configuration["JWT:Key"]!) < 32)
                throw new InvalidOperationException(
                    "JWT:Key must be at least 32 bytes. Use a long random secret.");

            // Not IsProduction(): a Staging (or misnamed) environment is
            // still deployed, and skipping the checks there reproduces
            // exactly the silent per-feature failures they exist to name.
            // Client:BaseUrl, when set, must be a real absolute origin: it is
            // baked into guest ticket links emailed to people with no account,
            // so a typo here strands them. Unset falls back to the first CORS
            // origin (the historical behaviour) for existing deployments.
            var clientBaseUrl = configuration["Client:BaseUrl"];
            if (!string.IsNullOrWhiteSpace(clientBaseUrl)
                && (!Uri.TryCreate(clientBaseUrl.Trim(), UriKind.Absolute, out var clientUri)
                    || (clientUri.Scheme != Uri.UriSchemeHttp && clientUri.Scheme != Uri.UriSchemeHttps)
                    || string.IsNullOrWhiteSpace(clientUri.Host)))
                throw new InvalidOperationException(
                    "Client:BaseUrl must be an absolute http(s) URL, e.g. https://clutched.example.com.");

            if (!env.IsDevelopment())
            {
                // Each of these otherwise fails later, one feature at a time:
                // no database, no OTP email, no image uploads. Name them all
                // at startup instead.
                var missing = new List<string>();
                if (string.IsNullOrWhiteSpace(ConnectionString))
                    missing.Add("ConnectionStrings:ValorantTournamentDb");
                foreach (var key in new[] { "BrevoSettings:ApiKey", "BrevoSettings:SenderEmail",
                                            "BrevoSettings:SenderName",
                                            "CloudinarySettings:CloudName", "CloudinarySettings:ApiKey",
                                            "CloudinarySettings:ApiSecret" })
                    if (string.IsNullOrWhiteSpace(configuration[key]))
                        missing.Add(key);
                if (missing.Count > 0)
                    throw new InvalidOperationException(
                        $"Missing configuration for environment '{env.EnvironmentName}': {string.Join(", ", missing)}.");
            }

            services.Configure<JWT>(configuration.GetSection("JWT"));
            services.Configure<CloudinarySettings>(configuration.GetSection("CloudinarySettings"));
            services.Configure<BrevoSettings>(configuration.GetSection("BrevoSettings"));

            // Configure global model state validation response
            services.Configure<ApiBehaviorOptions>(options =>
            {
                options.InvalidModelStateResponseFactory = context =>
                {
                    var errors = context.ModelState.Values
                        .SelectMany(v => v.Errors)
                        .Select(e => e.ErrorMessage)
                        .ToList();

                    var response = ApiResponse.BadRequest(errors);
                    return new BadRequestObjectResult(response);
                };
            });

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = !env.IsDevelopment();
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    // Issuer and audience are configured and stamped into every token this
                    // API issues, so validate them: a token minted for another service
                    // with the same key should not open this one.
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidIssuer = configuration["JWT:Issuer"],
                    ValidAudience = configuration["JWT:Audience"],
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["JWT:Key"])),
                    ClockSkew = TimeSpan.Zero
                };
                options.Events = new JwtBearerEvents
                {
                    // A SignalR client cannot send an Authorization header, so it passes the
                    // token as access_token on the hub request.
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];

                        if (!string.IsNullOrEmpty(accessToken) &&
                            context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },

                    // The stamp the token was minted under must still be
                    // the account's stamp, as the hub already required at
                    // join. Without this a token minted before a password
                    // change kept working on REST until it expired, while
                    // the player was told other sessions had been signed
                    // out. The cache keeps it off the database on the hot
                    // path (see SecurityStampCache); tokens minted before
                    // the claim existed skip the check until they expire.
                    // This also runs for the SignalR negotiate, which is
                    // fine: the same refusal, one step earlier.
                    OnTokenValidated = async context =>
                    {
                        var stamp = context.Principal?.FindFirstValue("sst");
                        if (stamp is null)
                            return;

                        var userId = context.Principal?.FindFirstValue("uid")
                            ?? context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        if (userId is null)
                        {
                            context.Fail("Session is no longer valid.");
                            return;
                        }

                        var db = context.HttpContext.RequestServices
                            .GetRequiredService<AppDbContext>();
                        var valid = await SecurityStampCache.Shared.ValidateAsync(
                            userId, stamp, async cancellationToken =>
                            {
                                // Only the stamp: project it instead of
                                // materialising the whole user row. The
                                // row's existence rides along so a deleted
                                // account still fails.
                                var row = await db.Users
                                    .AsNoTracking()
                                    .Where(u => u.Id == userId)
                                    .Select(u => new { u.SecurityStamp })
                                    .SingleOrDefaultAsync(cancellationToken);
                                return row is null
                                    ? null
                                    : row.SecurityStamp ?? string.Empty;
                            }, context.HttpContext.RequestAborted);
                        if (!valid)
                            context.Fail("Session is no longer valid.");
                    },

                    // fires when no token is provided, or the token is invalid/expired
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/json";

                        var response = ApiResponse.Unauthorized(
                            new List<string> { "You are not authorized. Please log in." });

                        // The API serializes camelCase, and the client reads errors and
                        // message. JsonSerializer.Serialize here used the bare defaults,
                        // so these two bodies came back PascalCase and read as nothing.
                        await context.Response.WriteAsJsonAsync(response);
                    },

                    // fires when the token is valid, but the user lacks the required role/policy
                    OnForbidden = async context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        context.Response.ContentType = "application/json";

                        var response = ApiResponse.Forbidden(
                            new List<string> { "You do not have permission to perform this action." });

                        await context.Response.WriteAsJsonAsync(response);
                    }
                };
            });

            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IProfileService, ProfileService>();
            services.AddScoped<IEmailService, BrevoEmailService>();
            // Singleton bounded queue + its one draining worker: the
            // fire-and-forget sends (password-reset codes, guest ticket
            // mail) enqueue here instead of spawning a Task.Run each,
            // so a mail-provider hang queues bounded work in order
            // instead of unbounded thread-pool work out of order.
            // Singleton daily mail budget: every send path reserves
            // against the same counters, or the priority caps are
            // fiction.
            services.AddSingleton<IEmailQuotaGuard, EmailQuotaGuard>();
            services.AddSingleton<EmailQueue>();
            services.AddSingleton<IEmailQueue>(
                sp => sp.GetRequiredService<EmailQueue>());
            services.AddHostedService<EmailBackgroundService>();
            services.AddScoped<IOTPService, OTPService>();
            // Singleton: the service holds one Cloudinary client (and its
            // HttpClient) for the process. Scoped meant a fresh client on
            // every request that touched a controller injecting it — even
            // plain tournament reads — which is how SNAT ports run out.
            services.AddSingleton<ISaveFileService, SaveFileService>();

            services.AddScoped<IMapService, MapService>();
            services.AddScoped<ITournamentService, TournamentService>();
            services.AddScoped<ITeamService, TeamService>();
            services.AddScoped<IBracketService, BracketService>();
            services.AddScoped<IMatchService, MatchService>();
            services.AddScoped<IVetoService, VetoService>();
            services.AddScoped<IMatchChatService, MatchChatService>();
            services.AddScoped<ITournamentAdminService, TournamentAdminService>();

            // Singleton: the sliding window has to outlive a single request.
            services.AddSingleton<FeedbackRateLimiter>();

            // Singleton: /health's cached verdict has to outlive a single
            // request. Factory registration so DI unambiguously picks the
            // scope-factory constructor over the test seam.
            services.AddSingleton(sp => new CachedDatabaseHealthCheck(
                sp.GetRequiredService<IServiceScopeFactory>()));
            services.AddScoped<IFeedbackService, FeedbackService>();
            services.AddScoped<ISupportTicketService, SupportTicketService>();

            // Hourly ticket-retention purge off the request path.
            services.AddHostedService<TicketPurgeBackgroundService>();

            // Six-hourly chat-screenshot retention cleanup (finished
            // tournaments past ChatImages:RetentionDays, default 30).
            services.AddHostedService<ChatImageCleanupBackgroundService>();

            return services;
        }
    }
}