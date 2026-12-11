using Microsoft.AspNetCore.Http;
using ValorantTournament.Application.DTOs.ChatDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IMatchChatService
    {
        Task<bool> CanAccessAsync(int matchId, string userId, bool isAdmin);
        Task<MatchChatResponseDTO> GetAsync(int matchId, string userId, bool isAdmin);
        Task<MatchMessageResponseDTO> SendAsync(int matchId, string userId, bool isAdmin, string? body, IFormFile? image);
    }
}
