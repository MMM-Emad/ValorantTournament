using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Authorization
{
    // Put this on a tournament-scoped action instead of [Authorize(Roles = "Admin")].
    // A main admin goes straight through, exactly as before; everyone else needs a row
    // in TournamentAdmins for the tournament the route points at.
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class RequireTournamentAdminAttribute : Attribute, IFilterFactory
    {
        public TournamentScope Scope { get; }

        public RequireTournamentAdminAttribute(TournamentScope scope = TournamentScope.Tournament)
        {
            Scope = scope;
        }

        public bool IsReusable => false;

        public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<TournamentAdminAuthorizationFilter>(serviceProvider, Scope);
    }

    public sealed class TournamentAdminAuthorizationFilter : IAsyncAuthorizationFilter
    {
        private readonly ITournamentAdminService _admins;
        private readonly TournamentScope _scope;

        public TournamentAdminAuthorizationFilter(ITournamentAdminService admins, TournamentScope scope)
        {
            _admins = admins;
            _scope = scope;
        }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var user = context.HttpContext.User;

            if (user?.Identity?.IsAuthenticated != true)
            {
                context.Result = new ObjectResult(
                    ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }))
                {
                    StatusCode = StatusCodes.Status401Unauthorized
                };

                return;
            }

            // A main admin keeps every right they had before this split.
            if (user.IsInRole("Admin"))
                return;

            var userId = UserIdOf(user);
            var tournamentId = await ResolveAsync(context, userId);

            if (userId is null
                || tournamentId is null
                || !await _admins.IsTournamentAdminAsync(tournamentId.Value, userId))
            {
                context.Result = new ObjectResult(
                    ApiResponse.Forbidden(new List<string> { "You do not run this tournament." }))
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
            }
        }

        private async Task<int?> ResolveAsync(AuthorizationFilterContext context, string? userId)
        {
            if (userId is null)
                return null;

            string[] keys;

            switch (_scope)
            {
                case TournamentScope.Match:
                    keys = new[] { "matchId", "id" };
                    break;

                case TournamentScope.Round:
                    keys = new[] { "roundId", "id" };
                    break;

                case TournamentScope.Team:
                    keys = new[] { "teamId", "id" };
                    break;

                default:
                    keys = new[] { "tournamentId", "id" };
                    break;
            }

            foreach (var name in keys)
            {
                var raw = context.RouteData.Values[name]?.ToString();

                if (int.TryParse(raw, out var id))
                    return await _admins.ResolveTournamentIdAsync(_scope, id);
            }

            return null;
        }

        private static string? UserIdOf(ClaimsPrincipal user) =>
            user.FindFirstValue("uid")
            ?? user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue("sub")
            ?? user.FindFirstValue("nameid");
    }
}