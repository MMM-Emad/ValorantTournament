using ValorantTournament.Application.DTOs.VetoDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IVetoService
    {
        Task<VetoResponseDTO> GetAsync(int matchId, string userId, bool isAdmin);
        Task<VetoResponseDTO> StartAsync(int matchId, string userId, bool isAdmin);
        Task<VetoResponseDTO> ActAsync(int matchId, int stepNumber, VetoActionDTO vetoActionDTO, string userId, bool isAdmin);
        Task<VetoResponseDTO> ResetAsync(int matchId, string userId, bool isAdmin);
    }
}
