using Microsoft.AspNetCore.Http;
using ValorantTournament.Application.DTOs;

namespace ValorantTournament.Application.Interfaces
{
    public interface ISaveFileService
    {
        Task<SaveFileResultDTO> UploadImageAsync(IFormFile image);
        Task<SaveFileResultDTO> UploadRawFileAsync(IFormFile file);
        Task<bool> DeleteFileAsync(string publicId, string resourceType);
    }
}
