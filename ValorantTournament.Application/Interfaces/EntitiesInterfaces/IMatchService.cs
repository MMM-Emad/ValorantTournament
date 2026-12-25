using ValorantTournament.Application.DTOs.MatchDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IMatchService
    {
        Task<MatchListResponseDTO> GetByTournamentAsync(int tournamentId, bool isAdmin);
        Task<MatchResponseDTO> GetByIdAsync(int matchId, bool isAdmin);
        Task<MatchResponseDTO> SetTimeAsync(int matchId, SetMatchTimeDTO setMatchTimeDTO);
        Task<MatchResponseDTO> ForfeitAsync(int matchId, ForfeitMatchDTO forfeitMatchDTO, string adminUserId);
        Task<MatchResponseDTO> EnterMapResultAsync(int matchId, int mapNumber, EnterMapResultDTO enterMapResultDTO, string adminUserId);
        Task<MatchResponseDTO> RevertResultAsync(int matchId, RevertMatchDTO revertMatchDTO, string adminUserId);
        Task<MatchResponseDTO> RemoveLastMapResultAsync(int matchId, int mapNumber, string adminUserId);
        Task<MatchResultLogListResponseDTO> GetResultLogAsync(int matchId);
    }
}
