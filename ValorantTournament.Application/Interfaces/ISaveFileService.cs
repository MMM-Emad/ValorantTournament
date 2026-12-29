using Microsoft.AspNetCore.Http;
using ValorantTournament.Application.DTOs;

namespace ValorantTournament.Application.Interfaces
{
    public interface ISaveFileService
    {
        Task<SaveFileResultDTO> UploadImageAsync(IFormFile image);
        Task<SaveFileResultDTO> UploadRawFileAsync(IFormFile file);
        Task<bool> DeleteFileAsync(string publicId, string resourceType);

        // Bulk delete (Cloudinary admin API, chunked at its 100-id cap).
        // Returns the ids that could not be deleted, so the caller can
        // log them instead of silently orphaning the assets.
        Task<IReadOnlyList<string>> DeleteFilesAsync(
            IReadOnlyCollection<string> publicIds, string resourceType);
    }
}
