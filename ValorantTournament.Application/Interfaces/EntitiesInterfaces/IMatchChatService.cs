using Microsoft.AspNetCore.Http;
using ValorantTournament.Application.DTOs.ChatDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface IMatchChatService
    {
        // teamId picks the room: null is the shared room both captains and
        // the admin share; a team id is that team's private admin chat,
        // open only to its captain and the admin.
        Task<bool> CanAccessAsync(int matchId, string userId, bool isAdmin, int? teamId = null);
        // beforeId pages backwards: the latest page when null, otherwise
        // the page of messages older than that id.
        Task<MatchChatResponseDTO> GetAsync(int matchId, string userId, bool isAdmin, int? teamId = null, int? beforeId = null);
        Task<MatchMessageResponseDTO> SendAsync(int matchId, string userId, bool isAdmin, string? body, IFormFile? image, int? teamId = null, CancellationToken cancellationToken = default);

        // Retention cleanup, run periodically by
        // ChatImageCleanupBackgroundService: screenshots of finished
        // tournaments past the retention window are deleted from
        // Cloudinary in bounded batches. Text stays.
        Task PurgeExpiredChatImagesAsync(CancellationToken cancellationToken = default);
    }
}
