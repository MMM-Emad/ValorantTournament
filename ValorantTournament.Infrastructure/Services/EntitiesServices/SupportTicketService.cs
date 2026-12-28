using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.DTOs.TicketDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // Support tickets, kept deliberately light: one open ticket per player,
    // a capped thread, no realtime and no polling — pages fetch on open and
    // after an action. Closed tickets are purged after 30 days, in small
    // batches on ticket creation and admin list loads, so there is no
    // background service and the table stays bounded.
    public class SupportTicketService : ISupportTicketService
    {
        private const int MaxTitleLength = 80;
        private const int MaxBodyLength = 2000;
        private const int MaxMessagesPerTicket = 50;
        private const int PageSize = 20;
        private const int PurgeBatch = 50;
        private static readonly TimeSpan ClosedRetention = TimeSpan.FromDays(30);
        private const long MaxImageSize = 5 * 1024 * 1024;
        private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly AppDbContext _context;
        private readonly ISaveFileService _files;
        private readonly ILogger<SupportTicketService> _logger;

        public SupportTicketService(AppDbContext context, ISaveFileService files,
            ILogger<SupportTicketService> logger)
        {
            _context = context;
            _files = files;
            _logger = logger;
        }

        public async Task<MyTicketResponseDTO> GetMineAsync(string userId)
        {
            var open = await _context.SupportTickets
                .Where(t => t.UserId == userId && t.Status == TicketStatus.Open)
                .OrderByDescending(t => t.CreatedAt)
                .FirstOrDefaultAsync();
            var closed = await _context.SupportTickets
                .Where(t => t.UserId == userId && t.Status == TicketStatus.Closed)
                .OrderByDescending(t => t.ClosedAt)
                .FirstOrDefaultAsync();

            // Viewing is reading: clear the owner's unread flag on both.
            var dirty = false;
            foreach (var ticket in new[] { open, closed })
            {
                if (ticket is { UnreadForUser: true })
                {
                    ticket.UnreadForUser = false;
                    dirty = true;
                }
            }
            if (dirty) await _context.SaveChangesAsync();

            return new MyTicketResponseDTO
            {
                Open = open is null ? null : await ToDTOAsync(open),
                LatestClosed = closed is null ? null : await ToDTOAsync(closed),
            };
        }

        public async Task<TicketResponseDTO> CreateAsync(string userId, CreateTicketForm form)
        {
            await PurgeExpiredAsync();

            var title = form.Title?.Trim();
            if (string.IsNullOrEmpty(title) || title.Length > MaxTitleLength)
                return Fail($"Give the ticket a title of at most {MaxTitleLength} characters.");

            if (!TryParseCategory(form.Category, out var category))
                return Fail("Pick a category: Account, Tournament, Match or Other.");

            var bodyError = ValidateBody(form.Body, form.Image, out var body);
            if (bodyError is not null) return Fail(bodyError);

            if (form.TournamentId is not null &&
                !await _context.Tournaments.AsNoTracking().AnyAsync(t => t.Id == form.TournamentId))
                return Fail("That tournament does not exist.");

            // One open ticket per player. The filtered unique index is the
            // real guard; this check is the friendly message for the common
            // case, and the insert below handles the race.
            if (await _context.SupportTickets.AsNoTracking()
                    .AnyAsync(t => t.UserId == userId && t.Status == TicketStatus.Open))
                return Fail("You already have an open ticket. Add to it, or close it first.");

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image);
            if (uploadError is not null) return Fail(uploadError);

            var now = DateTime.UtcNow;
            var ticket = new SupportTicket
            {
                UserId = userId,
                Title = title,
                Category = category,
                TournamentId = form.TournamentId,
                Status = TicketStatus.Open,
                CreatedAt = now,
                LastMessageAt = now,
                UnreadForAdmin = true,
                Messages = new List<SupportTicketMessage>
                {
                    new()
                    {
                        SenderUserId = userId,
                        FromAdmin = false,
                        Body = body,
                        ImageUrl = imageUrl,
                        ImagePublicId = publicId,
                        SentAt = now,
                    }
                }
            };
            _context.SupportTickets.Add(ticket);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Two creates racing: the filtered unique index let one win.
                _context.Entry(ticket).State = EntityState.Detached;
                await DeleteQuietlyAsync(publicId);
                return Fail("You already have an open ticket. Add to it, or close it first.");
            }

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket opened. We will reply here.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketResponseDTO> ReplyAsync(
            int ticketId, string userId, bool isMainAdmin, ReplyTicketForm form)
        {
            var ticket = await LoadAccessibleAsync(ticketId, userId, isMainAdmin);
            if (ticket is null) return NotFound();

            if (ticket.Status == TicketStatus.Closed)
                return Fail("This ticket is closed, so it is read-only. Open a new one if you still need help.");

            var bodyError = ValidateBody(form.Body, form.Image, out var body);
            if (bodyError is not null) return Fail(bodyError);

            var count = await _context.SupportTicketMessages
                .CountAsync(m => m.SupportTicketId == ticket.Id);
            if (count >= MaxMessagesPerTicket)
                return Fail($"This ticket has reached {MaxMessagesPerTicket} messages. Close it and open a new one.");

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image);
            if (uploadError is not null) return Fail(uploadError);

            // The upload can take a while; the other side may have closed
            // the ticket meanwhile. Re-check before posting.
            var stillOpen = await _context.SupportTickets.AsNoTracking()
                .AnyAsync(t => t.Id == ticket.Id && t.Status == TicketStatus.Open);
            if (!stillOpen)
            {
                await DeleteQuietlyAsync(publicId);
                return Fail("This ticket is closed, so it is read-only. Open a new one if you still need help.");
            }

            var fromAdmin = ticket.UserId != userId;
            var now = DateTime.UtcNow;
            _context.SupportTicketMessages.Add(new SupportTicketMessage
            {
                SupportTicketId = ticket.Id,
                SenderUserId = userId,
                FromAdmin = fromAdmin,
                Body = body,
                ImageUrl = imageUrl,
                ImagePublicId = publicId,
                SentAt = now,
            });
            ticket.LastMessageAt = now;
            if (fromAdmin)
            {
                ticket.UnreadForUser = true;
                ticket.UnreadForAdmin = false;
            }
            else
            {
                ticket.UnreadForAdmin = true;
                ticket.UnreadForUser = false;
            }
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                await DeleteQuietlyAsync(publicId);
                throw;
            }

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Reply sent.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketResponseDTO> CloseAsync(int ticketId, string userId, bool isMainAdmin)
        {
            var ticket = await LoadAccessibleAsync(ticketId, userId, isMainAdmin);
            if (ticket is null) return NotFound();

            if (ticket.Status == TicketStatus.Closed)
                return Fail("This ticket is already closed.");

            ticket.Status = TicketStatus.Closed;
            ticket.ClosedAt = DateTime.UtcNow;
            // A closed ticket needs no badge on either side.
            ticket.UnreadForAdmin = false;
            ticket.UnreadForUser = false;
            await _context.SaveChangesAsync();

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket closed. It stays readable for 30 days.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketListResponseDTO> ListForAdminAsync(
            string userId, bool isMainAdmin, int page, string? search)
        {
            await PurgeExpiredAsync();

            var scoped = await ScopedQueryAsync(userId, isMainAdmin);
            if (scoped is null)
                return new TicketListResponseDTO
                {
                    Message = "You do not run a tournament, so there are no tickets to show."
                };

            var query = scoped;
            var needle = search?.Trim();
            if (!string.IsNullOrEmpty(needle))
            {
                // Title or owner name; both are indexed columns on the join
                // side that matters at this scale, and the page is capped.
                query = query.Where(t => t.Title.Contains(needle) ||
                    _context.Users.Any(u => u.Id == t.UserId && u.UserName!.Contains(needle)));
            }

            var total = await query.CountAsync();
            var safePage = Math.Max(1, page);
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            safePage = Math.Min(safePage, totalPages);

            // Open first, then most recent activity: the admin's queue.
            var rows = await query
                .OrderBy(t => t.Status)
                .ThenByDescending(t => t.LastMessageAt)
                .Skip((safePage - 1) * PageSize)
                .Take(PageSize)
                .Select(t => new
                {
                    t.Id, t.Title, t.Category, t.Status, t.TournamentId, t.UserId,
                    t.CreatedAt, t.LastMessageAt, t.UnreadForAdmin,
                    MessageCount = t.Messages.Count,
                })
                .ToListAsync();

            var names = await NamesAsync(rows.Select(r => r.UserId).Distinct().ToList());
            var tournamentNames = await TournamentNamesAsync(
                rows.Where(r => r.TournamentId is not null).Select(r => r.TournamentId!.Value).Distinct().ToList());

            return new TicketListResponseDTO
            {
                IsSuccess = true,
                Message = "Tickets loaded.",
                Items = rows.Select(r => new TicketListItemDTO
                {
                    Id = r.Id,
                    Title = r.Title,
                    Category = r.Category.ToString(),
                    Status = r.Status.ToString(),
                    TournamentId = r.TournamentId,
                    TournamentName = r.TournamentId is null
                        ? null
                        : tournamentNames.GetValueOrDefault(r.TournamentId.Value),
                    UserName = names.GetValueOrDefault(r.UserId, "Player"),
                    CreatedAt = r.CreatedAt,
                    LastMessageAt = r.LastMessageAt,
                    UnreadForAdmin = r.UnreadForAdmin,
                    MessageCount = r.MessageCount,
                }).ToList(),
                Page = safePage,
                PageSize = PageSize,
                TotalCount = total,
                TotalPages = totalPages,
                OpenCount = await scoped.CountAsync(t => t.Status == TicketStatus.Open),
            };
        }

        public async Task<TicketResponseDTO> GetForAdminAsync(int ticketId, string userId, bool isMainAdmin)
        {
            var ticket = await LoadAccessibleAsync(ticketId, userId, isMainAdmin, adminOnly: true);
            if (ticket is null) return NotFound();

            if (ticket.UnreadForAdmin)
            {
                ticket.UnreadForAdmin = false;
                await _context.SaveChangesAsync();
            }

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket loaded.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketCountDTO> OpenCountAsync(string userId, bool isMainAdmin)
        {
            var scoped = await ScopedQueryAsync(userId, isMainAdmin);
            if (scoped is null) return new TicketCountDTO { OpenCount = 0 };
            return new TicketCountDTO
            {
                OpenCount = await scoped.CountAsync(t => t.Status == TicketStatus.Open)
            };
        }

        // The admin scope, decided here like the players directory: a main
        // admin sees every ticket, a tournament admin only tickets linked
        // to tournaments they run, anyone else gets null (nothing).
        private async Task<IQueryable<SupportTicket>?> ScopedQueryAsync(string userId, bool isMainAdmin)
        {
            if (isMainAdmin)
                return _context.SupportTickets.AsNoTracking();

            var managedIds = await _context.TournamentAdmins.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Select(a => a.TournamentId)
                .ToListAsync();
            if (managedIds.Count == 0) return null;

            return _context.SupportTickets.AsNoTracking()
                .Where(t => t.TournamentId != null && managedIds.Contains(t.TournamentId.Value));
        }

        // Owner, main admin, or the admin of the linked tournament. Anyone
        // else gets the same null as a missing id, so tickets cannot be
        // probed by walking ids.
        private async Task<SupportTicket?> LoadAccessibleAsync(
            int ticketId, string userId, bool isMainAdmin, bool adminOnly = false)
        {
            var ticket = await _context.SupportTickets
                .FirstOrDefaultAsync(t => t.Id == ticketId);
            if (ticket is null) return null;

            if (!adminOnly && ticket.UserId == userId) return ticket;
            if (isMainAdmin) return ticket;
            if (ticket.TournamentId is not null &&
                await _context.TournamentAdmins.AsNoTracking().AnyAsync(a =>
                    a.TournamentId == ticket.TournamentId && a.UserId == userId))
                return ticket;

            _context.Entry(ticket).State = EntityState.Detached;
            return null;
        }

        // Bounded, opportunistic: at most PurgeBatch tickets per call, on
        // paths that already write or list. Screenshot assets go with rows.
        private async Task PurgeExpiredAsync()
        {
            var cutoff = DateTime.UtcNow - ClosedRetention;
            var expired = await _context.SupportTickets
                .Where(t => t.Status == TicketStatus.Closed && t.ClosedAt != null && t.ClosedAt < cutoff)
                .OrderBy(t => t.ClosedAt)
                .Take(PurgeBatch)
                .Select(t => t.Id)
                .ToListAsync();
            if (expired.Count == 0) return;

            var publicIds = await _context.SupportTicketMessages.AsNoTracking()
                .Where(m => expired.Contains(m.SupportTicketId) && m.ImagePublicId != null)
                .Select(m => m.ImagePublicId!)
                .ToListAsync();

            // Messages cascade from the ticket.
            await _context.SupportTickets
                .Where(t => expired.Contains(t.Id))
                .ExecuteDeleteAsync();

            foreach (var publicId in publicIds)
                await DeleteQuietlyAsync(publicId);
        }

        private async Task<TicketDTO> ToDTOAsync(SupportTicket ticket)
        {
            var messages = await _context.SupportTicketMessages.AsNoTracking()
                .Where(m => m.SupportTicketId == ticket.Id)
                .OrderBy(m => m.SentAt)
                .ThenBy(m => m.Id)
                .ToListAsync();
            var names = await NamesAsync(
                messages.Select(m => m.SenderUserId).Append(ticket.UserId).Distinct().ToList());
            var tournamentName = ticket.TournamentId is null
                ? null
                : (await TournamentNamesAsync(new List<int> { ticket.TournamentId.Value }))
                    .GetValueOrDefault(ticket.TournamentId.Value);

            return new TicketDTO
            {
                Id = ticket.Id,
                Title = ticket.Title,
                Category = ticket.Category.ToString(),
                Status = ticket.Status.ToString(),
                TournamentId = ticket.TournamentId,
                TournamentName = tournamentName,
                UserId = ticket.UserId,
                UserName = names.GetValueOrDefault(ticket.UserId, "Player"),
                CreatedAt = ticket.CreatedAt,
                LastMessageAt = ticket.LastMessageAt,
                ClosedAt = ticket.ClosedAt,
                UnreadForAdmin = ticket.UnreadForAdmin,
                UnreadForUser = ticket.UnreadForUser,
                MessageCount = messages.Count,
                Messages = messages.Select(m => new TicketMessageDTO
                {
                    Id = m.Id,
                    SenderUserId = m.SenderUserId,
                    SenderName = names.GetValueOrDefault(m.SenderUserId, "Player"),
                    FromAdmin = m.FromAdmin,
                    Body = m.Body,
                    ImageUrl = m.ImageUrl,
                    SentAt = m.SentAt,
                }).ToList(),
            };
        }

        private async Task<Dictionary<string, string>> NamesAsync(List<string> userIds)
        {
            if (userIds.Count == 0) return new Dictionary<string, string>();
            var users = await _context.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.UserName })
                .ToListAsync();
            return users.ToDictionary(u => u.Id, u => u.UserName ?? "Player");
        }

        private async Task<Dictionary<int, string>> TournamentNamesAsync(List<int> ids)
        {
            if (ids.Count == 0) return new Dictionary<int, string>();
            var rows = await _context.Tournaments.AsNoTracking()
                .Where(t => ids.Contains(t.Id))
                .Select(t => new { t.Id, t.Name })
                .ToListAsync();
            return rows.ToDictionary(t => t.Id, t => t.Name);
        }

        private static string? ValidateBody(string? rawBody, IFormFile? image, out string? body)
        {
            body = string.IsNullOrWhiteSpace(rawBody) ? null : rawBody.Trim();
            if (body is null && image is null)
                return "Write something or attach a screenshot.";
            if (body is not null && body.Length > MaxBodyLength)
                return $"A message is at most {MaxBodyLength} characters.";
            return null;
        }

        // Category by exact name only: Enum.TryParse would also accept "1"
        // and comma combinations, which are not categories anyone picked.
        private static bool TryParseCategory(string? value, out TicketCategory category)
        {
            category = TicketCategory.Other;
            foreach (var name in Enum.GetNames<TicketCategory>())
            {
                if (string.Equals(name, value?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    category = Enum.Parse<TicketCategory>(name);
                    return true;
                }
            }
            return false;
        }

        private async Task<(string? Url, string? PublicId, string? Error)> SaveImageAsync(IFormFile? image)
        {
            if (image is null) return (null, null, null);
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
                _logger.LogError(ex, "Ticket screenshot upload failed");
                return (null, null, "The screenshot could not be uploaded. Try again.");
            }
        }

        private async Task DeleteQuietlyAsync(string? publicId)
        {
            if (string.IsNullOrWhiteSpace(publicId)) return;
            try { await _files.DeleteFileAsync(publicId, "image"); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete ticket screenshot {PublicId}", publicId);
            }
        }

        private static TicketResponseDTO Fail(string message) =>
            new() { IsSuccess = false, Message = message };

        private static TicketResponseDTO NotFound() =>
            new() { IsSuccess = false, Message = "Ticket not found.", NotFound = true };
    }
}
