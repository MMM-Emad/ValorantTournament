using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.DTOs.ChatDTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // The per-match rooms: one shared room for the two captains and the
    // admin (the captain uploads the result screenshot there and the admin
    // types the score on the match page), plus a private room per team
    // where only that team's captain and the admin talk.
    public class MatchChatService : IMatchChatService
    {
        // The client compresses screenshots to ~250 KB WebP before
        // upload, so 2 MB server-side is generous headroom, not a
        // squeeze -- and it caps what one upload can cost the
        // Cloudinary free tier (25 credits/month) if compression is
        // bypassed.
        private const long MaxImageSize = 2 * 1024 * 1024;

        // Screenshot caps for captains (admins exempt, so the admin
        // can always post the result): 15 per captain per room and
        // 30 per room. A BO5 needs about five result screenshots, so
        // 15 is three series' worth -- the final screenshot is never
        // the one refused unless a captain spent the budget on junk,
        // and even then the admin's own upload stays open. Without
        // a cap, one captain at the 10/min image rate limit could
        // push gigabytes an hour into Cloudinary. Text is uncapped:
        // it costs no quota, and a message cap locked busy rooms.
        private const int MaxImagesPerCaptainPerRoom = 15;
        private const int MaxImagesPerRoom = 30;
        private const int PageSize = 200;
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

        public async Task<MatchChatResponseDTO> GetAsync(int matchId, string userId, bool isAdmin, int? teamId = null, int? beforeId = null)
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

            // One page at a time, back in chronological order: a long
            // room used to ship its whole history on every open and
            // reconnect. beforeId pages backwards from the oldest id the
            // client holds. Ordered by id alone, not SentAt: the cursor
            // is an id, and parallel sends can land with SentAt slightly
            // out of id order, which would skip or repeat a message at
            // the page boundary. One extra row answers HasMore.
            var page = await _context.MatchMessages
                .AsNoTracking()
                .Where(m => m.MatchRoomId == room.Id
                            && (beforeId == null || m.Id < beforeId.Value))
                .OrderByDescending(m => m.Id)
                .Take(PageSize + 1)
                .ToListAsync();
            var hasMore = page.Count > PageSize;
            var messages = page.Take(PageSize).Reverse().ToList();

            var names = await NamesAsync(messages.Select(m => m.SenderUserId).Distinct().ToList());

            return new MatchChatResponseDTO
            {
                IsSuccess = true,
                Message = "Chat loaded.",
                Messages = messages.Select(m => ToDTO(m, names, teamId)).ToList(),
                HasMore = hasMore,
                Channels = channels
            };
        }

        public async Task<MatchMessageResponseDTO> SendAsync(
            int matchId,
            string userId,
            bool isAdmin,
            string? body,
            IFormFile? image,
            int? teamId = null,
            CancellationToken cancellationToken = default)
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
                // Cap check before the upload, not only under the lock
                // below: a full room must not still accept screenshots
                // to Cloudinary just to refuse them.
                if (!isAdmin)
                {
                    var capRefusal = await ImageCapRefusalAsync(room.Id, userId);
                    if (capRefusal is not null)
                        return new MatchMessageResponseDTO { IsSuccess = false, Message = capRefusal };
                }

                var saved = await SaveImageAsync(image, cancellationToken);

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

            // The insert runs under the match's chat lock (see
            // MatchChatLockScope): a revert
            // cleanup or tournament delete tearing this room down either
            // already committed — the room check below then refuses
            // instead of posting into the new pairing's room — or waits
            // for this message and deletes its screenshot with the row.
            // The upload already happened, outside the lock, and a
            // refusal's asset delete also waits until the lock is
            // released, so Cloudinary latency never blocks the room.
            string? lockedRefusal = null;
            MatchMessage? message = null;
            Exception? insertFailure = null;
            {
                await using var chatLock = await MatchChatLockScope
                    .BeginAsync(_context, new[] { matchId }, timeoutMs: 10000);
                if (!chatLock.Acquired)
                {
                    lockedRefusal =
                        "The chat is busy right now, please try again in a moment.";
                }
                else if (!await _context.MatchRooms.AnyAsync(r => r.Id == room.Id))
                {
                    lockedRefusal =
                        "This chat was reset while you were sending, so the message was not posted.";
                }
                else if (imageUrl is not null && !isAdmin
                    && await ImageCapRefusalAsync(room.Id, userId) is { } capRefusal)
                {
                    // Rechecked under the lock: two screenshots racing
                    // at the cap edge both passed the pre-upload check.
                    lockedRefusal = capRefusal;
                }
                else
                {
                    message = new MatchMessage
                    {
                        MatchRoomId = room.Id,
                        SenderUserId = userId,
                        Type = imageUrl is null ? MessageType.Text : MessageType.Image,
                        Body = text,
                        ImageUrl = imageUrl,
                        // Stored so room teardown can delete the asset,
                        // not just the row.
                        ImagePublicId = publicId,
                        SentAt = DateTime.UtcNow
                    };

                    _context.MatchMessages.Add(message);
                    try
                    {
                        await _context.SaveChangesAsync();
                        await chatLock.CommitAsync();
                    }
                    catch (Exception ex)
                    {
                        insertFailure = ex;
                    }
                }
            }

            if (insertFailure is not null)
            {
                await DeleteQuietlyAsync(publicId);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo
                    .Capture(insertFailure).Throw();
            }

            if (lockedRefusal is not null)
            {
                await DeleteQuietlyAsync(publicId);
                return new MatchMessageResponseDTO { IsSuccess = false, Message = lockedRefusal };
            }

            var names = await NamesAsync(new List<string> { userId });

            return new MatchMessageResponseDTO
            {
                IsSuccess = true,
                Message = "Message sent.",
                Sent = ToDTO(message!, names, teamId)
            };
        }

        // Null when this captain may still post a screenshot here.
        // Counts image rows only (legacy rows included: they carry an
        // ImageUrl even when the public id was never recorded).
        private async Task<string?> ImageCapRefusalAsync(int roomId, string userId)
        {
            var mine = await _context.MatchMessages.AsNoTracking()
                .CountAsync(m => m.MatchRoomId == roomId
                    && m.SenderUserId == userId && m.ImageUrl != null);
            if (mine >= MaxImagesPerCaptainPerRoom)
                return $"You have already posted {MaxImagesPerCaptainPerRoom} screenshots " +
                    "in this room. Ask the admin to post any further result screenshot.";

            var roomImages = await _context.MatchMessages.AsNoTracking()
                .CountAsync(m => m.MatchRoomId == roomId && m.ImageUrl != null);
            if (roomImages >= MaxImagesPerRoom)
                return $"This room already has {MaxImagesPerRoom} screenshots. " +
                    "Ask the admin to post any further result screenshot.";

            return null;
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
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // The other first message won the unique index; use its
                // room. Only a unique violation means that: any other
                // failure (the match was deleted under us, a dropped
                // connection) used to fall into this catch too and
                // surface as a bare "sequence contains no elements"
                // from the re-read, masking the real error.
                _context.Entry(room).State = EntityState.Detached;
                var winner = await _context.MatchRooms
                    .FirstOrDefaultAsync(r => r.MatchId == matchId && r.TeamId == teamId);
                if (winner is not null) return winner;
                throw;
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
            // An empty room asks for no names; without the guard that
            // was still a round trip with an always-false predicate.
            if (userIds.Count == 0) return new Dictionary<string, string>();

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

        private async Task<(string? Url, string? PublicId, string? Error)> SaveImageAsync(
            IFormFile image, CancellationToken cancellationToken)
        {
            if (image.Length == 0)
                return (null, null, "The screenshot is empty.");

            if (image.Length > MaxImageSize)
                return (null, null, "A screenshot is at most 2 MB.");

            var extension = Path.GetExtension(image.FileName).ToLowerInvariant();

            if (!AllowedExtensions.Contains(extension))
                return (null, null, "A screenshot has to be png, jpg or webp.");

            try
            {
                var uploaded = await _files.UploadImageAsync(image, cancellationToken);

                if (string.IsNullOrWhiteSpace(uploaded.URL))
                    return (null, null, "The screenshot could not be uploaded. Try again.");

                return (uploaded.URL, uploaded.PublicId, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (BadRequestException ex)
            {
                // A renamed non-image stops at the magic-bytes check
                // with a specific reason; do not flatten it into
                // "try again" (the banner path already surfaces it).
                return (null, null, ex.Message);
            }
            catch (Exception ex)
            {
                // Cloudinary unreachable or misconfigured: the message is simply not sent.
                _logger.LogError(ex, "Screenshot upload failed");
                return (null, null, "The screenshot could not be uploaded. Try again.");
            }
        }

        // 2601/2627: unique index / unique constraint. The message
        // check covers the SQLite test database, which has no
        // SqlException. Same rule as the ticket service.
        private static bool IsUniqueViolation(Exception ex)
        {
            for (var current = ex; current is not null; current = current.InnerException)
            {
                if (current is SqlException sql && sql.Number is 2601 or 2627)
                    return true;
                if (current.Message.Contains(
                        "UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
