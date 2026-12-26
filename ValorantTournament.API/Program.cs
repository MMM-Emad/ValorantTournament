using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.OpenApi;
using ValorantTournament.API.Json;
using ValorantTournament.API.Middleware;
using ValorantTournament.API.Hubs;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Infrastructure.DependencyInjection;

namespace ValorantTournament.API
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Behind Cloudflare or Azure App Service the request reaches the app as plain HTTP
            // from the proxy, and the real scheme and client IP travel in the X-Forwarded-*
            // headers. Without this the app answers every call with a redirect to https the
            // browser can never satisfy, and the rate limiter sees one address for everybody.
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

                // The hop addresses are not known ahead of time (Cloudflare rotates them and the
                // app only ever sees App Service's front end), so trust the hop. That is safe
                // only while the app is reachable through the proxy alone: keep the App Service
                // access restrictions on so nothing can call it directly and forge the header.
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();

                // Cloudflare in front of App Service is two hops. The default
                // limit of 1 unwraps only App Service and leaves the Cloudflare
                // edge address as the client IP, so every player behind that
                // edge shares one rate-limit bucket and one login-delay pair.
                // Set ForwardedHeaders:ForwardLimit=1 if there is no Cloudflare
                // (or other CDN) in front: trusting one hop too many lets a
                // caller forge the leftmost X-Forwarded-For entry.
                options.ForwardLimit =
                    builder.Configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit") ?? 2;
            });

            var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();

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
            builder.Services.AddSignalR()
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

            app.UseCors();

            app.UseAuthentication();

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
