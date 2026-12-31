using ValorantTournament.Application.DTOs.PlayerDTOs;
using ValorantTournament.Application.DTOs.TournamentDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    // What a route id points at, so the authorization filter knows which table to read
    // before it can name the tournament.
    public enum TournamentScope
    {
        Tournament = 0,
        Match = 1,
        Round = 2,
        Team = 3
    }

    // The one place that answers "may this user run this tournament".
    public interface ITournamentAdminService
    {
        // The Admin role claim: today's admin, now called a main admin.
        Task<bool> IsMainAdminAsync(string? userId);

        // A row in TournamentAdmins for this tournament, and nothing else.
        Task<bool> IsTournamentAdminAsync(int tournamentId, string? userId);

        // Main admin, or a row for this tournament. This is the rule every
        // tournament-scoped endpoint goes through.
        Task<bool> CanManageAsync(int tournamentId, string? userId);

        // CanManageAsync without the cache, for the registration
        // write gates. Adding an admin commits (releasing the
        // registration lock) before the cache bump lands, so a
        // create/join waking in that gap read a cached false and a
        // player-admin was born. The gates already hold the shared
        // registration lock, which serialises them against the add,
        // so a direct read here is settled state.
        Task<bool> CanManageFreshAsync(int tournamentId, string? userId);
        Task<bool> CanManageMatchAsync(int matchId, string? userId);
        Task<bool> CanManageTeamAsync(int teamId, string? userId);

        // Turns the id of a match, a round or a team into the tournament it belongs to.
        Task<int?> ResolveTournamentIdAsync(TournamentScope scope, int id);

        // The players directory: every account for a main admin, only the
        // members of teams in the tournaments this user runs otherwise.
        // Refused (IsSuccess false) for anyone who runs nothing.
        Task<PlayerDirectoryResponseDTO> ListPlayersAsync(string userId, bool isMainAdmin, string? search = null, int? tournamentId = null, int page = 1, int pageSize = 50);

        Task<TournamentAdminListResponseDTO> ListAsync(int tournamentId);
        Task<TournamentAdminResponseDTO> AddAsync(int tournamentId, string email, string addedByUserId);
        Task<TournamentAdminResponseDTO> RemoveAsync(int tournamentId, string userId);
    }
}