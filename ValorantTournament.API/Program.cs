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

            builder.Services.AddCors(options =>
            {
                options.AddDefaultPolicy(policy =>
                {
                    policy.WithOrigins(
                                        "http://localhost:5173",
                                        "https://localhost:5173")
                          .AllowAnyMethod()
                          .AllowAnyHeader()
                          .AllowCredentials();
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
            builder.Services.AddSignalR();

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

            app.UseMiddleware<ExceptionHandlingMiddleware>();

            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("/swagger/v1/swagger.json", "Valorant Tournament API v1");
                c.RoutePrefix = string.Empty;
            });

            if(!app.Environment.IsDevelopment())
            {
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
