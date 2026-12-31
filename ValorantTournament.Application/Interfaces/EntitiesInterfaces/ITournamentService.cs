using Microsoft.AspNetCore.Http;
using ValorantTournament.Application.DTOs.TournamentDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface ITournamentService
    {
        Task<TournamentListResponseDTO> GetAllAsync(string? status);
        Task<TournamentResponseDTO> GetByIdAsync(int id);
        Task<TournamentResponseDTO> GetBySlugAsync(string slug);
        Task<TournamentResponseDTO> CreateAsync(CreateTournamentDTO createTournamentDTO, string userId);
        Task<TournamentResponseDTO> UpdateAsync(int id, UpdateTournamentDTO updateTournamentDTO);
        Task<TournamentResponseDTO> SetStatusAsync(int id, UpdateTournamentStatusDTO updateTournamentStatusDTO);
        Task<TournamentResponseDTO> SetBannerAsync(int id, IFormFile? banner, CancellationToken cancellationToken = default);

        // Rules belong to the tournament: a main admin or one of its own admins may
        // edit them, and only until registration closes.
        Task<TournamentResponseDTO> UpdateRulesAsync(int id, UpdateTournamentRulesDTO dto, string userId, bool isMainAdmin);

        // The Discord invite is the tournament admin's to fix at any time, so it
        // has its own endpoint instead of riding the general update.
        Task<TournamentResponseDTO> UpdateDiscordInviteAsync(int id, UpdateTournamentDiscordDTO dto, string userId, bool isMainAdmin);
        Task<TournamentResponseDTO> DeleteAsync(int id);

        // The admin area's list: every tournament for a main admin, only the ones this
        // user runs for a tournament admin.
        Task<TournamentListResponseDTO> GetManagedAsync(string userId, bool isMainAdmin);
    }
}