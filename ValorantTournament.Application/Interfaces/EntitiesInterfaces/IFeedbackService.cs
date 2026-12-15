using ValorantTournament.Application.DTOs.FeedbackDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IFeedbackService
    {
        Task<FeedbackResponseDTO> CreateAsync(CreateFeedbackDTO createFeedbackDTO, string? ipAddress, string? userId);
        Task<FeedbackListResponseDTO> ListAsync(int page, int pageSize);
    }
}
