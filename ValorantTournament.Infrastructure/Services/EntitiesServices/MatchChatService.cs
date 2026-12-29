using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.DTOs.ChatDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // The per-match rooms: one shared room for the two captains and the
    // admin (the captain uploads the result screenshot there and the admin
    // types the score on the match page), plus a private room per team
    // where only that team's captain and the admin talk.
    public class MatchChatService : IMatchChatService
    {
        private const long MaxImageSize = 5 * 1024 * 1024;
        private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly AppDbContext _context;
        private readonly ISaveFileService _files;
        private readonly ILogger<MatchChatService> _logger;

        public MatchChatService(AppDbContext context, ISaveFileService files,
            ILogger<MatchChatService> logger)
        {
            _context = context;
            _files = files;
            _logger = logger;
        }

        public async Task<bool> CanAccessAsync(int matchId, string userId, bool isAdmin, int? teamId = null)
        {
            // Projection, not Include(Round).Include(Tournament): this
            // runs on every chat read/send and hub join, and the includes
            // dragged the whole tournament row (Rules text included)
            // along just to answer "published yet, and when does it
            // open". Only the fields the checks below read are fetched.
            var match = await _context.Matches
                .AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => new
                {
                    m.TeamAId,
                    m.TeamBId,
                    m.Status,
                    m.ScheduledAt,
                    RoundScheduledAt = m.Round.ScheduledAt,
                    BracketPublishedAt = m.Tournament.BracketPublishedAt,
                })
                .FirstOrDefaultAsync();

            if (match is null) return false;

            // A private channel exists only for a team actually in this
            // match — for the admin too, so a stray team id cannot conjure
            // a room (or probe whether some other match has one).
            if (teamId is not null && teamId != match.TeamAId && teamId != match.TeamBId)
                return false;

            if (isAdmin) return true;

            // The room stays shut until the bracket is published and the
            // match opens — the same rule MatchSchedule.BlockedReason
            // states, on the projected fields.
            if (match.BracketPublishedAt is null) return false;
            var opensAt = match.ScheduledAt ?? match.RoundScheduledAt;
            var locked = match.Status is not (MatchStatus.Done or MatchStatus.Forfeit or MatchStatus.Bye)
                && (opensAt is null
                    || DateTime.SpecifyKind(opensAt.Value, DateTimeKind.Utc) > DateTime.UtcNow);
            if (locked) return false;

            if (teamId is not null)
            {
                // The private room belongs to that team's captain alone;
                // the opposing captain gets the same refusal as a stranger.
                return await _context.Teams
                    .AsNoTracking()
                    .AnyAsync(t => t.Id == teamId && t.CaptainUserId == userId);
            }

            var teamIds = new List<int>();
            if (match.TeamAId is not null) teamIds.Add(match.TeamAId.Value);
            if (match.TeamBId is not null) teamIds.Add(match.TeamBId.Value);

            if (teamIds.Count == 0) return false;

            return await _context.Teams
                .AsNoTracking()
                .AnyAsync(t => teamIds.Contains(t.Id) && t.CaptainUserId == userId);
        }

        // The private channels this caller may open, so the client can
        // build its tabs from the server's answer instead of guessing
        // which team (if any) the caller captains.
        private async Task<List<MatchChatChannelDTO>> ChannelsAsync(int matchId, string userId, bool isAdmin)
        {
            var match = await _context.Matches
                .AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => new { m.TeamAId, m.TeamBId })
                .FirstOrDefaultAsync();
            if (match is null) return new List<MatchChatChannelDTO>();

            var teamIds = new List<int>();
            if (match.TeamAId is not null) teamIds.Add(match.TeamAId.Value);
            if (match.TeamBId is not null) teamIds.Add(match.TeamBId.Value);
            if (teamIds.Count == 0) return new List<MatchChatChannelDTO>();

            var teams = await _context.Teams
                .AsNoTracking()
                .Where(t => teamIds.Contains(t.Id) && (isAdmin || t.CaptainUserId == userId))
                .Select(t => new { t.Id, t.Name })
                .ToListAsync();

            // Keep match order (A then B), not database order.
            return teamIds
                .Where(id => teams.Any(t => t.Id == id))
                .Select(id => new MatchChatChannelDTO
                {
                    TeamId = id,
                    TeamName = teams.First(t => t.Id == id).Name
                })
                .ToList();
        }

        public async Task<MatchChatResponseDTO> GetAsync(int matchId, string userId, bool isAdmin, int? teamId = null)
        {
            if (!await CanAccessAsync(matchId, userId, isAdmin, teamId))
                return new MatchChatResponseDTO
                {
                    IsSuccess = false,
                    Message = "Only the two captains and the admin can open this chat."
                };

            var channels = await ChannelsAsync(matchId, userId, isAdmin);

            var room = await _context.MatchRooms
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.MatchId == matchId && r.TeamId == teamId);

            if (room is null)
                return new MatchChatResponseDTO
                {
                    IsSuccess = true,
                    Message = "No messages yet.",
                    Channels = channels
                };

            // Latest 200 only, back in chronological order: a long room
            // used to ship its whole history on every open and reconnect.
            // The client merges by message id, so a capped page is safe.
            var messages = await _context.MatchMessages
                .AsNoTracking()
                .Where(m => m.MatchRoomId == room.Id)
                .OrderByDescending(m => m.SentAt)
                .ThenByDescending(m => m.Id)
                .Take(200)
                .ToListAsync();
            messages.Reverse();

            var names = await NamesAsync(messages.Select(m => m.SenderUserId).Distinct().ToList());

            return new MatchChatResponseDTO
            {
                IsSuccess = true,
                Message = "Chat loaded.",
                Messages = messages.Select(m => ToDTO(m, names, teamId)).ToList(),
                Channels = channels
            };
        }

        public async Task<MatchMessageResponseDTO> SendAsync(
            int matchId,
            string userId,
            bool isAdmin,
            string? body,
            IFormFile? image,
            int? teamId = null)
        {
            var refusal = await WriteRefusalAsync(matchId, userId, isAdmin, teamId);
            if (refusal is not null)
                return new MatchMessageResponseDTO { IsSuccess = false, Message = refusal };

            var text = string.IsNullOrWhiteSpace(body) ? null : body.Trim();

            if (text is null && image is null)
                return new MatchMessageResponseDTO { IsSuccess = false, Message = "Write something or attach a screenshot." };

            if (text is not null && text.Length > 2000)
                return new MatchMessageResponseDTO { IsSuccess = false, Message = "A message is at most 2000 characters." };

            // Room first: two first messages racing used to split across two
            // rooms (or lose one to the unique index) after the upload.
            var room = await GetOrCreateRoomAsync(matchId, teamId);

            string? imageUrl = null;
            string? publicId = null;

            if (image is not null)
            {
                var saved = await SaveImageAsync(image);

                if (saved.Error is not null)
                    return new MatchMessageResponseDTO { IsSuccess = false, Message = saved.Error };

                imageUrl = saved.Url;
                publicId = saved.PublicId;

                // The upload can take a while; the match may have ended (or
                // the captain changed) meanwhile. Re-check before posting,
                // and do not leave the image orphaned on Cloudinary.
                refusal = await WriteRefusalAsync(matchId, userId, isAdmin, teamId);
                if (refusal is not null)
                {
                    await DeleteQuietlyAsync(publicId);
                    return new MatchMessageResponseDTO { IsSuccess = false, Message = refusal };
                }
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
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                await DeleteQuietlyAsync(publicId);
                throw;
            }

            var names = await NamesAsync(new List<string> { userId });

            return new MatchMessageResponseDTO
            {
                IsSuccess = true,
                Message = "Message sent.",
                Sent = ToDTO(message, names, teamId)
            };
        }

        private async Task<string?> WriteRefusalAsync(int matchId, string userId, bool isAdmin, int? teamId)
        {
            if (!await CanAccessAsync(matchId, userId, isAdmin, teamId))
                return "Only the two captains and the admin can post in this chat.";

            // Nobody writes into an unpublished draft, admin included: one
            // message there makes the bracket un-redrawable for good
            // ("Redrawing would delete match chat"), and the draw is still
            // the admin's to change until it is published.
            var match = await _context.Matches
                .AsNoTracking()
                .Where(m => m.Id == matchId)
                .Select(m => new { m.Status, Published = m.Tournament!.BracketPublishedAt != null })
                .FirstOrDefaultAsync();

            if (match is null || !match.Published)
                return "The bracket is not published yet, so the chat is closed.";

            // Reading stays open, writing does not: the room is for talking
            // through the game, and it is read-only once the result is in.
            // A bye never opens at all.
            return match.Status is MatchStatus.Done or MatchStatus.Forfeit or MatchStatus.Bye
                ? "This match is over, so the room is read-only."
                : null;
        }

        private async Task<MatchRoom> GetOrCreateRoomAsync(int matchId, int? teamId)
        {
            var room = await _context.MatchRooms
                .FirstOrDefaultAsync(r => r.MatchId == matchId && r.TeamId == teamId);
            if (room is not null) return room;

            room = new MatchRoom { MatchId = matchId, TeamId = teamId, CreatedAt = DateTime.UtcNow };
            _context.MatchRooms.Add(room);
            try
            {
                await _context.SaveChangesAsync();
                return room;
            }
            catch (DbUpdateException)
            {
                // The other first message won the unique index; use its room.
                _context.Entry(room).State = EntityState.Detached;
                return await _context.MatchRooms.FirstAsync(r => r.MatchId == matchId && r.TeamId == teamId);
            }
        }

        private async Task DeleteQuietlyAsync(string? publicId)
        {
            if (string.IsNullOrWhiteSpace(publicId)) return;
            try { await _files.DeleteFileAsync(publicId, "image"); }
            catch (Exception ex)
            {
                // Best effort: the refusal matters more than the orphan.
                _logger.LogWarning(ex, "Could not delete orphaned screenshot {PublicId}", publicId);
            }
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

        private static MatchMessageDTO ToDTO(MatchMessage message, Dictionary<string, string> names, int? teamId) => new MatchMessageDTO
        {
            Id = message.Id,
            SenderUserId = message.SenderUserId,
            SenderName = names.TryGetValue(message.SenderUserId, out var name) ? name : "Player",
            Type = message.Type.ToString(),
            Body = message.Body,
            ImageUrl = message.ImageUrl,
            SentAt = message.SentAt,
            TeamId = teamId
        };

        private async Task<(string? Url, string? PublicId, string? Error)> SaveImageAsync(IFormFile image)
        {
            if (image.Length == 0)
                return (null, null, "The screenshot is empty.");

            if (image.Length > MaxImageSize)
                return (null, null, "A screenshot is at most 5 MB.");

            var extension = Path.GetExtension(image.FileName).ToLowerInvariant();

            if (!AllowedExtensions.Contains(extension))
                return (null, null, "A screenshot has to be png, jpg or webp.");

            try
            {
                var uploaded = await _files.UploadImageAsync(image);

                if (string.IsNullOrWhiteSpace(uploaded.URL))
                    return (null, null, "The screenshot could not be uploaded. Try again.");

                return (uploaded.URL, uploaded.PublicId, null);
            }
            catch (Exception ex)
            {
                // Cloudinary unreachable or misconfigured: the message is simply not sent.
                _logger.LogError(ex, "Screenshot upload failed");
                return (null, null, "The screenshot could not be uploaded. Try again.");
            }
        }
    }
}
