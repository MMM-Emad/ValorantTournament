using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.DTOs.ChatDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // The per-match room: the two captains and the admin. The captain uploads the result
    // screenshot here and the admin types the score on the match page.
    public class MatchChatService : IMatchChatService
    {
        private const long MaxImageSize = 5 * 1024 * 1024;
        private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly AppDbContext _context;
        private readonly ISaveFileService _files;

        public MatchChatService(AppDbContext context, ISaveFileService files)
        {
            _context = context;
            _files = files;
        }

        public async Task<bool> CanAccessAsync(int matchId, string userId, bool isAdmin)
        {
            var match = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Round)
                .Include(m => m.Tournament)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null) return false;
            if (isAdmin) return true;

            // The room stays shut until the bracket is published and the match opens.
            if (MatchSchedule.BlockedReason(match, DateTime.UtcNow) is not null) return false;

            var teamIds = new List<int>();
            if (match.TeamAId is not null) teamIds.Add(match.TeamAId.Value);
            if (match.TeamBId is not null) teamIds.Add(match.TeamBId.Value);

            if (teamIds.Count == 0) return false;

            return await _context.Teams
                .AsNoTracking()
                .AnyAsync(t => teamIds.Contains(t.Id) && t.CaptainUserId == userId);
        }

        public async Task<MatchChatResponseDTO> GetAsync(int matchId, string userId, bool isAdmin)
        {
            if (!await CanAccessAsync(matchId, userId, isAdmin))
                return new MatchChatResponseDTO
                {
                    IsSuccess = false,
                    Message = "Only the two captains and the admin can open this chat."
                };

            var room = await _context.MatchRooms
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.MatchId == matchId);

            if (room is null)
                return new MatchChatResponseDTO { IsSuccess = true, Message = "No messages yet." };

            var messages = await _context.MatchMessages
                .AsNoTracking()
                .Where(m => m.MatchRoomId == room.Id)
                .OrderBy(m => m.SentAt)
                .ThenBy(m => m.Id)
                .ToListAsync();

            var names = await NamesAsync(messages.Select(m => m.SenderUserId).Distinct().ToList());

            return new MatchChatResponseDTO
            {
                IsSuccess = true,
                Message = "Chat loaded.",
                Messages = messages.Select(m => ToDTO(m, names)).ToList()
            };
        }

        public async Task<MatchMessageResponseDTO> SendAsync(
            int matchId,
            string userId,
            bool isAdmin,
            string? body,
            IFormFile? image)
        {
            if (!await CanAccessAsync(matchId, userId, isAdmin))
                return new MatchMessageResponseDTO
                {
                    IsSuccess = false,
                    Message = "Only the two captains and the admin can post in this chat."
                };

            // Reading stays open, writing does not: the room is for talking through the game, and the
            // design has it read-only once the result is in.
            var status = await _context.Matches
                .AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => (MatchStatus?)m.Status)
                .FirstOrDefaultAsync();

            if (status is MatchStatus.Done or MatchStatus.Forfeit)
                return new MatchMessageResponseDTO
                {
                    IsSuccess = false,
                    Message = "This match is over, so the room is read-only."
                };


            var text = string.IsNullOrWhiteSpace(body) ? null : body.Trim();

            if (text is null && image is null)
                return new MatchMessageResponseDTO { IsSuccess = false, Message = "Write something or attach a screenshot." };

            if (text is not null && text.Length > 2000)
                return new MatchMessageResponseDTO { IsSuccess = false, Message = "A message is at most 2000 characters." };

            string? imageUrl = null;

            if (image is not null)
            {
                var saved = await SaveImageAsync(image);

                if (saved.Error is not null)
                    return new MatchMessageResponseDTO { IsSuccess = false, Message = saved.Error };

                imageUrl = saved.Url;
            }

            var room = await _context.MatchRooms.FirstOrDefaultAsync(r => r.MatchId == matchId);

            if (room is null)
            {
                room = new MatchRoom { MatchId = matchId, CreatedAt = DateTime.UtcNow };
                _context.MatchRooms.Add(room);
                await _context.SaveChangesAsync();
            }

            var message = new MatchMessage
            {
                MatchRoomId = room.Id,
                SenderUserId = userId,
                Type = imageUrl is null ? MessageType.Text : MessageType.Image,
                Body = text,
                ImageUrl = imageUrl,
                SentAt = DateTime.UtcNow
            };

            _context.MatchMessages.Add(message);
            await _context.SaveChangesAsync();

            var names = await NamesAsync(new List<string> { userId });

            return new MatchMessageResponseDTO
            {
                IsSuccess = true,
                Message = "Message sent.",
                Sent = ToDTO(message, names)
            };
        }

        private async Task<Dictionary<string, string>> NamesAsync(List<string> userIds)
        {
            var users = await _context.Users
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.UserName })
                .ToListAsync();

            return users.ToDictionary(u => u.Id, u => u.UserName ?? "Player");
        }

        private static MatchMessageDTO ToDTO(MatchMessage message, Dictionary<string, string> names) => new MatchMessageDTO
        {
            Id = message.Id,
            SenderUserId = message.SenderUserId,
            SenderName = names.TryGetValue(message.SenderUserId, out var name) ? name : "Player",
            Type = message.Type.ToString(),
            Body = message.Body,
            ImageUrl = message.ImageUrl,
            SentAt = message.SentAt
        };

        private async Task<(string? Url, string? Error)> SaveImageAsync(IFormFile image)
        {
            if (image.Length == 0)
                return (null, "The screenshot is empty.");

            if (image.Length > MaxImageSize)
                return (null, "A screenshot is at most 5 MB.");

            var extension = Path.GetExtension(image.FileName).ToLowerInvariant();

            if (!AllowedExtensions.Contains(extension))
                return (null, "A screenshot has to be png, jpg or webp.");

            try
            {
                var uploaded = await _files.UploadImageAsync(image);

                if (string.IsNullOrWhiteSpace(uploaded.URL))
                    return (null, "The screenshot could not be uploaded. Try again.");

                return (uploaded.URL, null);
            }
            catch (Exception)
            {
                // Cloudinary unreachable or misconfigured: the message is simply not sent.
                return (null, "The screenshot could not be uploaded. Try again.");
            }
        }
    }
}
