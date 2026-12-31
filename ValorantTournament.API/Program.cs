using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.SignalR;
using Microsoft.OpenApi;
using ValorantTournament.API.Json;
using ValorantTournament.API.Middleware;
using ValorantTournament.API.Hubs;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Infrastructure.DependencyInjection;

namespace ValorantTournament.API
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // 1 MB global request-body ceiling: every JSON body this API
            // takes is a few KB, so the Kestrel default (~28 MB) only
            // sized the abuse. The image-upload endpoints opt back up
            // to 6 MB with [RequestSizeLimit], which overrides this
            // per request before the body is read.
            builder.WebHost.ConfigureKestrel(options =>
                options.Limits.MaxRequestBodySize = 1024 * 1024);

            // Behind Cloudflare or Azure App Service the request reaches the app as plain HTTP
            // from the proxy, and the real scheme and client IP travel in the X-Forwarded-*
            // headers. Without this the app answers every call with a redirect to https the
            // browser can never satisfy, and the rate limiter sees one address for everybody.
            // How many proxy hops to unwrap from X-Forwarded-For. There is
            // no safe default to guess: trusting one hop too many lets any
            // caller forge the leftmost entry and walk around every per-IP
            // limit (rate limiting, login delay, feedback), while trusting
            // one too few leaves a proxy's address as the client IP and
            // every player behind it shares one bucket. So outside
            // Development the value must be set explicitly for the actual
            // deployment — 1 for a single proxy (App Service alone, nginx,
            // IIS), 2 for Cloudflare in front of App Service — and startup
            // refuses to guess. Development defaults to the safe 1.
            var forwardLimit = builder.Configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit");
            if (forwardLimit is null)
            {
                if (!builder.Environment.IsDevelopment())
                    throw new InvalidOperationException(
                        "ForwardedHeaders:ForwardLimit is not configured. Set it to the number of " +
                        "proxy hops in front of the API (1 for a single proxy such as App Service " +
                        "alone, 2 for Cloudflare in front of App Service). Trusting a hop too many " +
                        "lets callers forge X-Forwarded-For and bypass every per-IP limit.");
                forwardLimit = 1;
            }
            if (forwardLimit is < 1 or > 5)
                throw new InvalidOperationException(
                    $"ForwardedHeaders:ForwardLimit is {forwardLimit}; it must be between 1 and 5, " +
                    "the number of proxy hops actually in front of the API.");

            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

                // The hop addresses are not known ahead of time (Cloudflare rotates them and the
                // app only ever sees App Service's front end), so trust the hops. That is safe
                // only while the app is reachable through the proxy alone: keep the App Service
                // access restrictions on (with Cloudflare, allow Cloudflare's IP ranges only)
                // so nothing can call the origin directly and forge the header.
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
                options.ForwardLimit = forwardLimit.Value;
            });

            // A trailing slash copied from the browser address bar never
            // matches an Origin header (origins have no path), so CORS
            // would silently block the deployed site. Trim it here.
            var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                ?.Select(o => o?.Trim().TrimEnd('/'))
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Select(o => o!)
                .ToArray();

            if (allowedOrigins is null || allowedOrigins.Length == 0)
            {
                // Falling back to localhost in production means the deployed
                // site is silently CORS-blocked with nothing in the logs.
                if (!builder.Environment.IsDevelopment())
                    throw new InvalidOperationException(
                        "Cors:AllowedOrigins is not configured. Set it to the site's origin(s) in production.");

                allowedOrigins = new[] { "http://localhost:5173", "https://localhost:5173" };
            }

            builder.Services.AddCors(options =>
            {
                options.AddDefaultPolicy(policy =>
                {
                    policy.WithOrigins(allowedOrigins)
                          .AllowAnyMethod()
                          .AllowAnyHeader()
                          .AllowCredentials()
                          // Without this the browser hides the correlation id
                          // from client code, and a bug report cannot quote
                          // the reference the error message points at.
                          .WithExposedHeaders(ExceptionHandlingMiddleware.CorrelationIdHeader);
                });
            });

            // Bracket/match/team payloads are large, repetitive JSON;
            // Brotli/Gzip cut them by roughly an order of magnitude on
            // the wire. EnableForHttps is required or nothing compresses
            // in production. The payloads carry no per-request secrets
            // reflected into attacker-controlled content, so the usual
            // compression-oracle concern does not apply here.
            builder.Services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
                options.Providers.Add<BrotliCompressionProvider>();
                options.Providers.Add<GzipCompressionProvider>();
                options.MimeTypes = ResponseCompressionDefaults.MimeTypes
                    .Concat(new[] { "application/json" });
            });

            builder.Services.AddControllers()
                .AddJsonOptions(options =>
                 {
                     // Every date is stored in UTC but EF hands it back with no offset, which the
                     // browser would read as local time. These write the Z and read it back as UTC.
                     options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
                     options.JsonSerializerOptions.Converters.Add(new NullableUtcDateTimeConverter());
                 });
            // Same UTC converters as the controllers: hub payloads carry
            // DateTimes too (chat SentAt), and the default protocol would
            // write them without the Z the client reads as UTC.
            // One shared instance: the filter holds the per-user call
            // windows and connection counts. AddFilter<T>() would go through HubFilterFactory and
            // build a fresh filter per invocation, so the windows would
            // always be empty and the limit would never trigger.
            builder.Services.AddSignalR(options =>
                    options.AddFilter(new HubInvocationRateLimitFilter()))
                .AddJsonProtocol(options =>
                {
                    options.PayloadSerializerOptions.Converters.Add(new UtcDateTimeConverter());
                    options.PayloadSerializerOptions.Converters.Add(new NullableUtcDateTimeConverter());
                });

            // Global per-IP limiter plus the named policies the controllers opt into.
            builder.Services.AddApiRateLimiting();

            builder.Services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo { Title = "Valorant Tournament API", Version = "v1" });
                c.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "JWT Authorization header using the Bearer scheme."
                });
                c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("bearer", document)] = []
                });
            });

            builder.Services.InfrastructureConfiguration(builder.Configuration, builder.Environment);

            // Immediate match-chat eviction for the Infrastructure
            // services that end access (captain transfer, tournament
            // admin removal, password/email session kills): they see
            // only the Application interface, the hub registry is
            // here. The sweep that backstops it is hosted, not a
            // Task.Run loop started by the first join.
            builder.Services.AddSingleton<IMatchChatConnectionRevoker,
                MatchChatConnectionRevoker>();
            builder.Services.AddHostedService<MatchChatRevocationSweepService>();

            var app = builder.Build();

            // First in the pipeline: everything below, including the HTTPS redirect and the
            // rate limiter, reads the real scheme and client IP from here.
            app.UseForwardedHeaders();

            app.UseMiddleware<ExceptionHandlingMiddleware>();

            // Swagger is a map of the whole API, admin endpoints included, and at the root it also
            // answers GET / in production. Development only. If you ever need it on a deployed
            // environment, add an explicit config switch here rather than dropping the guard.
            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI(c =>
                {
                    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Valorant Tournament API v1");
                    c.RoutePrefix = string.Empty;
                });
            }

            if (!app.Environment.IsDevelopment())
            {
                // HSTS first, then the redirect: browsers that have seen the
                // header never make the plain-HTTP request at all. Behind
                // the proxy the forwarded proto is what marks a request
                // HTTPS, so the header rides the real HTTPS responses.
                app.UseHsts();
                app.UseHttpsRedirection();
            }

            app.UseResponseCompression();

            app.UseCors();

            app.UseAuthentication();

            // Captures the login email for the per-(account, IP) bucket;
            // must run before the rate limiter that reads it.
            app.UseMiddleware<LoginAccountBucketMiddleware>();

            // Flags screenshot posts for the tighter chat image bucket;
            // also before the rate limiter that reads it.
            app.UseMiddleware<ChatImageBucketMiddleware>();

            // After authentication, so a signed-in player is counted by user id, and before
            // authorization, so a request that will be refused is still counted.
            app.UseRateLimiter();

            app.UseAuthorization();


            app.MapControllers();
            app.MapHub<MatchChatHub>("/hubs/match-chat");

            app.Run();
        }
    }
}
