using Microsoft.AspNetCore.Http;
using ValorantTournament.Application.DTOs;

namespace ValorantTournament.Application.Interfaces
{
    public interface ISaveFileService
    {
        // Uploads take the caller's request-abort signal: nothing is
        // stored yet, so a disconnected caller should not hold the
        // provider call (or the request) open. Deletes are cleanup
        // after a commit and deliberately take none — the Cloudinary
        // SDK's DestroyAsync has no token overload either, and a
        // cancelled cleanup is just a leaked asset.
        Task<SaveFileResultDTO> UploadImageAsync(IFormFile image,
            CancellationToken cancellationToken = default);
        Task<SaveFileResultDTO> UploadRawFileAsync(IFormFile file,
            CancellationToken cancellationToken = default);
        Task<bool> DeleteFileAsync(string publicId, string resourceType);

        // Bulk delete (Cloudinary admin API, chunked at its 100-id cap).
        // Returns the ids that could not be deleted, so the caller can
        // log them instead of silently orphaning the assets.
        Task<IReadOnlyList<string>> DeleteFilesAsync(
            IReadOnlyCollection<string> publicIds, string resourceType,
            CancellationToken cancellationToken = default);
    }
}
