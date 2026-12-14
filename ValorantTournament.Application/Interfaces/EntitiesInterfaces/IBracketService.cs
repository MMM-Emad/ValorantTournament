using ValorantTournament.Application.DTOs.BracketDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IBracketService
    {
        Task<BracketResponseDTO> GetAsync(int tournamentId, bool isAdmin);
        Task<BracketResponseDTO> PublishAsync(int tournamentId);
        Task<BracketResponseDTO> GenerateAsync(int tournamentId, GenerateBracketDTO generateBracketDTO);
        Task<BracketResponseDTO> SetRoundTimeAsync(int roundId, SetRoundTimeDTO setRoundTimeDTO);
        Task<StandingsResponseDTO> GetStandingsAsync(int tournamentId);
    }
}