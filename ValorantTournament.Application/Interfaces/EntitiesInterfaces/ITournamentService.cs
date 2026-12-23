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
        Task<TournamentResponseDTO> SetBannerAsync(int id, IFormFile? banner);

        // Rules belong to the tournament: a main admin or one of its own admins may
        // edit them, and only before the tournament starts.
        Task<TournamentResponseDTO> UpdateRulesAsync(int id, UpdateTournamentRulesDTO dto, string userId, bool isMainAdmin);
        Task<TournamentResponseDTO> DeleteAsync(int id);

        // The admin area's list: every tournament for a main admin, only the ones this
        // user runs for a tournament admin.
        Task<TournamentListResponseDTO> GetManagedAsync(string userId, bool isMainAdmin);
    }
}