using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using System.Net;
using ValorantTournament.Application.DTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Infrastructure.Settings;
using Account = CloudinaryDotNet.Account;

namespace ValorantTournament.Infrastructure.Services
{
    public class SaveFileService : ISaveFileService
    {
        private readonly Cloudinary _cloudinary;
        private const long MaxSize = 10 * 1024 * 1024;

        public SaveFileService(IOptions<CloudinarySettings> options)
        {
            var account = new Account(
                options.Value.CloudName,
                options.Value.ApiKey,
                options.Value.ApiSecret
            );

            _cloudinary = new Cloudinary(account);
            _cloudinary.Api.Secure = true;
        }

        public async Task<SaveFileResultDTO> UploadImageAsync(IFormFile file)
        {
            ValidateFile(file, MaxSize);
            ValidateImage(file);

            // The stream belongs to the request body; Cloudinary reads it during the
            // upload, so it is released straight after instead of waiting for the GC.
            using var stream = file.OpenReadStream();

            var uploadParams = new ImageUploadParams
            {
                File = new FileDescription(file.FileName, stream),
                PublicId = Guid.NewGuid().ToString()
            };

            var result = await _cloudinary.UploadAsync(uploadParams);
            if (result.Error is not null)
                throw new Exception($"Cloudinary upload failed: {result.Error.Message}");

            return new SaveFileResultDTO { URL = result.SecureUrl.ToString(), PublicId = result.PublicId };
        }

        public async Task<SaveFileResultDTO> UploadRawFileAsync(IFormFile file)
        {
            ValidateFile(file, MaxSize);

            using var stream = file.OpenReadStream();

            var uploadParams = new RawUploadParams
            {
                File = new FileDescription(file.FileName, stream),
                PublicId = Guid.NewGuid().ToString()
            };

            var result = await _cloudinary.UploadAsync(uploadParams);
            if (result.Error is not null)
                throw new Exception($"Cloudinary upload failed: {result.Error.Message}");

            return new SaveFileResultDTO { URL = result.SecureUrl.ToString(), PublicId = result.PublicId };
        }

        public async Task<bool> DeleteFileAsync(string publicId, string resourceType)
        {
            var deletionParams = new DeletionParams(publicId)
            {
                ResourceType = resourceType == "raw" ? ResourceType.Raw : ResourceType.Image
            };

            var result = await _cloudinary.DestroyAsync(deletionParams);
            return result.StatusCode == HttpStatusCode.OK;
        }

        // Screenshots and banners are images; anything else is refused here rather
        // than trusted to Cloudinary, whatever the caller checked.
        private static readonly HashSet<string> ImageExtensions =
            new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" };
        private static readonly HashSet<string> ImageContentTypes =
            new(StringComparer.OrdinalIgnoreCase) { "image/png", "image/jpeg", "image/webp" };

        private static void ValidateImage(IFormFile file)
        {
            if (!ImageExtensions.Contains(Path.GetExtension(file.FileName))
                || !ImageContentTypes.Contains(file.ContentType))
                throw new BadRequestException("Only png, jpg or webp images can be uploaded.");
        }

        private static void ValidateFile(IFormFile file, long maxSize)
        {
            if (file is null || file.Length == 0)
                throw new BadRequestException("No file provided.");
            if (file.Length > maxSize)
                throw new BadRequestException($"File size exceeds the {maxSize / (1024 * 1024)}MB limit.");
        }
    }
}
