using ValorantTournament.Application.DTOs.MapDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IMapService
    {
        Task<MapListResponseDTO> GetAllAsync();
        Task<MapListResponseDTO> GetActiveAsync();
        Task<MapResponseDTO> CreateAsync(CreateMapDTO createMapDTO);
        Task<MapResponseDTO> SetStatusAsync(int id, UpdateMapStatusDTO updateMapStatusDTO);
        Task<MapResponseDTO> UpdateAsync(int id, CreateMapDTO updateMapDTO);
    }
}
