using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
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
        private readonly ILogger<SaveFileService> _logger;
        private const long MaxSize = 10 * 1024 * 1024;

        public SaveFileService(IOptions<CloudinarySettings> options, ILogger<SaveFileService> logger)
        {
            var account = new Account(
                options.Value.CloudName,
                options.Value.ApiKey,
                options.Value.ApiSecret
            );

            _cloudinary = new Cloudinary(account);
            _cloudinary.Api.Secure = true;
            _logger = logger;
        }

        public async Task<SaveFileResultDTO> UploadImageAsync(IFormFile file,
            CancellationToken cancellationToken = default)
        {
            ValidateFile(file, MaxSize);
            await ValidateImageAsync(file, cancellationToken);

            // The stream belongs to the request body; Cloudinary reads it during the
            // upload, so it is released straight after instead of waiting for the GC.
            using var stream = file.OpenReadStream();

            var uploadParams = new ImageUploadParams
            {
                File = new FileDescription(file.FileName, stream),
                PublicId = Guid.NewGuid().ToString()
            };

            var result = await _cloudinary.UploadAsync(uploadParams, cancellationToken);
            if (result.Error is not null || result.SecureUrl is null)
            {
                _logger.LogError("Cloudinary image upload failed: {Error}",
                    result.Error?.Message ?? "no URL returned");
                throw new Exception("Cloudinary upload failed.");
            }

            return new SaveFileResultDTO { URL = result.SecureUrl.ToString(), PublicId = result.PublicId };
        }

        public async Task<SaveFileResultDTO> UploadRawFileAsync(IFormFile file,
            CancellationToken cancellationToken = default)
        {
            ValidateFile(file, MaxSize);

            using var stream = file.OpenReadStream();

            var uploadParams = new RawUploadParams
            {
                File = new FileDescription(file.FileName, stream),
                PublicId = Guid.NewGuid().ToString()
            };

            // "raw" explicitly: the one-argument call resolved to the
            // image overload (RawUploadParams derives from it), so a
            // raw file was uploaded as an image.
            var result = await _cloudinary.UploadAsync(
                uploadParams, "raw", cancellationToken);
            if (result.Error is not null || result.SecureUrl is null)
            {
                _logger.LogError("Cloudinary raw upload failed: {Error}",
                    result.Error?.Message ?? "no URL returned");
                throw new Exception("Cloudinary upload failed.");
            }

            return new SaveFileResultDTO { URL = result.SecureUrl.ToString(), PublicId = result.PublicId };
        }

        public async Task<bool> DeleteFileAsync(string publicId, string resourceType)
        {
            var deletionParams = new DeletionParams(publicId)
            {
                ResourceType = resourceType == "raw" ? ResourceType.Raw : ResourceType.Image
            };

            var result = await _cloudinary.DestroyAsync(deletionParams);
            var deleted = result.StatusCode == HttpStatusCode.OK;
            if (!deleted)
                _logger.LogWarning(
                    "Cloudinary delete failed for {PublicId}: {Status} {Error}",
                    publicId, result.StatusCode, result.Error?.Message);
            return deleted;
        }

        public async Task<IReadOnlyList<string>> DeleteFilesAsync(
            IReadOnlyCollection<string> publicIds, string resourceType,
            CancellationToken cancellationToken = default)
        {
            var ids = publicIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToList();
            if (ids.Count == 0) return Array.Empty<string>();

            // One asset goes through the upload API's Destroy, like
            // DeleteFileAsync, not the admin API: the admin API has
            // its own much tighter rate limit, and the common cleanup
            // (one screenshot from a revert, a guest close, a refused
            // send) was spending it a call at a time until a real
            // bulk purge found the quota gone.
            if (ids.Count == 1)
            {
                try
                {
                    return await DeleteFileAsync(ids[0], resourceType)
                        ? Array.Empty<string>()
                        : ids;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Cloudinary delete failed for {PublicId}", ids[0]);
                    return ids;
                }
            }

            var type = resourceType == "raw" ? ResourceType.Raw : ResourceType.Image;
            var failed = new List<string>();
            // The admin API takes at most 100 public ids per call.
            foreach (var chunk in ids.Chunk(100))
            {
                try
                {
                    var result = await _cloudinary.DeleteResourcesAsync(
                        new DelResParams { PublicIds = chunk.ToList(), ResourceType = type },
                        cancellationToken);
                    foreach (var id in chunk)
                    {
                        // "deleted" and "not_found" both mean the asset is
                        // gone; anything else (or a missing entry) is a
                        // failure the caller should hear about.
                        if (result.Deleted is null
                            || !result.Deleted.TryGetValue(id, out var state)
                            || (state != "deleted" && state != "not_found"))
                            failed.Add(id);
                    }
                    if (result.Error is not null)
                        _logger.LogWarning(
                            "Cloudinary bulk delete reported an error: {Error}",
                            result.Error.Message);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Cloudinary bulk delete failed for {Count} assets", chunk.Length);
                    failed.AddRange(chunk);
                }
            }
            return failed;
        }

        // Screenshots and banners are images; anything else is refused here rather
        // than trusted to Cloudinary, whatever the caller checked.
        private static readonly HashSet<string> ImageExtensions =
            new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" };
        private static readonly HashSet<string> ImageContentTypes =
            new(StringComparer.OrdinalIgnoreCase) { "image/png", "image/jpeg", "image/webp" };

        private static async Task ValidateImageAsync(IFormFile file, CancellationToken cancellationToken)
        {
            if (!ImageExtensions.Contains(Path.GetExtension(file.FileName))
                || !ImageContentTypes.Contains(file.ContentType))
                throw new BadRequestException("Only png, jpg or webp images can be uploaded.");

            // Extension and ContentType are whatever the caller claims; the
            // header bytes are not. A renamed script or archive stops here
            // instead of being stored and served back as an "image".
            var header = new byte[12];
            int read;
            using (var stream = file.OpenReadStream())
                read = await stream.ReadAsync(header.AsMemory(0, header.Length), cancellationToken);

            bool png = read >= 8
                && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            bool jpeg = read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
            bool webp = read >= 12
                && header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                && header.AsSpan(8, 4).SequenceEqual("WEBP"u8);

            if (!png && !jpeg && !webp)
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
