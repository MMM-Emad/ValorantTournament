using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.DTOs.TicketDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services.EmailVerficationServices;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // Support tickets, kept deliberately light: one open ticket per player,
    // a capped thread, no realtime and no polling — pages fetch on open and
    // after an action. A player keeps at most three closed tickets (the
    // create-close-create loop cannot stack rows or bury the admin queue),
    // and those are purged after 30 days, in small batches on ticket
    // creation and admin list loads, so there is no background service
    // and the table stays bounded. Guest tickets (for
    // someone who cannot sign in at all) are capped at 50 open in total,
    // reached through a secret emailed link, and deleted outright on
    // close; a guest ticket idle for 14 days is purged the same way.
    public class SupportTicketService : ISupportTicketService
    {
        private const int MaxTitleLength = 80;
        private const int MaxBodyLength = 2000;
        private const int MaxMessagesPerTicket = 50;
        private const int PageSize = 20;
        private const int PurgeBatch = 50;
        private const int MaxOpenGuestTickets = 50;
        private const int MaxClosedTicketsPerUser = 3;
        private const int MaxGuestNameLength = 60;
        private static readonly TimeSpan ClosedRetention = TimeSpan.FromDays(30);
        private static readonly TimeSpan GuestIdleRetention = TimeSpan.FromDays(14);

        // Resend-link budget per email, in memory like the OTP budget:
        // one a minute, five an hour, so the endpoint cannot be used to
        // mail-bomb an inbox or rotate a victim's link in a loop.
        private static readonly ConcurrentDictionary<string, List<DateTime>> ResendBudget = new();
        private static readonly object ResendGate = new();

        // Guest emails share the Brevo quota with password resets and
        // email changes, so they get a hard global ceiling well under
        // it: a create/close loop from many addresses can waste guest
        // mail, never the auth mail. In memory like the other budgets
        // (single instance); a restart refills it, which only matters
        // under an active flood.
        private const int MaxGuestEmailsPerDay = 100;
        private static readonly object GuestEmailGate = new();
        private static DateTime _guestEmailDayUtc;
        private static int _guestEmailsToday;
        private const long MaxImageSize = 5 * 1024 * 1024;
        private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly AppDbContext _context;
        private readonly ISaveFileService _files;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<SupportTicketService> _logger;

        public SupportTicketService(AppDbContext context, ISaveFileService files,
            IServiceScopeFactory scopeFactory, IConfiguration configuration,
            ILogger<SupportTicketService> logger)
        {
            _context = context;
            _files = files;
            _scopeFactory = scopeFactory;
            _configuration = configuration;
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
            // Trim any closed stack built up before the cap existed.
            await TrimClosedTicketsAsync(userId);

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
            // One email per unread stretch: if the guest has not looked
            // since the last admin reply, they were already told.
            var guestAlreadyNotified = ticket.UnreadForUser;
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

            // A guest has no badge to notice: tell them by email, pointing
            // at the original link (only its hash is stored, so no new
            // link can be minted here — resend covers a lost one).
            if (fromAdmin && ticket.GuestEmail is not null && !guestAlreadyNotified)
            {
                if (TryReserveGuestEmail())
                    SendGuestEmailInBackground(ticket.GuestEmail,
                        EmailTemplates.GuestTicketAdminReplied(ticket.Title, SupportUrl()));
                else
                    _logger.LogWarning(
                        "Guest email daily budget spent; admin-reply notice skipped.");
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

            // A guest ticket leaves nothing behind: closing deletes the
            // rows and screenshots at once, no retention, no email.
            if (ticket.UserId is null)
                return await DeleteGuestTicketAsync(ticket);

            ticket.Status = TicketStatus.Closed;
            ticket.ClosedAt = DateTime.UtcNow;
            // A closed ticket needs no badge on either side.
            ticket.UnreadForAdmin = false;
            ticket.UnreadForUser = false;
            await _context.SaveChangesAsync();
            await TrimClosedTicketsAsync(ticket.UserId);

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket closed. Your newest three closed tickets stay readable for up to 30 days.",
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
                    (t.GuestName != null && t.GuestName.Contains(needle)) ||
                    (t.GuestEmail != null && t.GuestEmail.Contains(needle)) ||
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
                    t.GuestName, t.GuestEmail,
                    t.CreatedAt, t.LastMessageAt, t.UnreadForAdmin,
                    MessageCount = t.Messages.Count,
                })
                .ToListAsync();

            var names = await NamesAsync(rows.Where(r => r.UserId is not null)
                .Select(r => r.UserId!).Distinct().ToList());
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
                    UserName = r.GuestName ?? names.GetValueOrDefault(r.UserId ?? string.Empty, "Player"),
                    IsGuest = r.UserId is null,
                    GuestEmail = r.GuestEmail,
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


        // ---- Guest tickets -------------------------------------------------
        // For someone who cannot sign in at all. No account, so the bounds
        // are the protection: at most 50 open in total, one per email, a
        // honeypot and the write rate limit, and deletion the moment the
        // ticket closes. The secret link is the only credential.

        public async Task<TicketResponseDTO> CreateGuestAsync(CreateGuestTicketForm form)
        {
            // Honeypot first, same as feedback: a filled trap gets the exact
            // answer a real ticket gets, and nothing is written or emailed.
            if (!string.IsNullOrWhiteSpace(form.Website))
                return new TicketResponseDTO { IsSuccess = true, Message = GuestOpenedMessage };

            await PurgeExpiredAsync();

            var name = form.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > MaxGuestNameLength)
                return Fail($"Tell us your name (at most {MaxGuestNameLength} characters).");

            var email = NormalizeEmail(form.Email);
            if (email is null)
                return Fail("That email address does not look right.");

            var title = form.Title?.Trim();
            if (string.IsNullOrEmpty(title) || title.Length > MaxTitleLength)
                return Fail($"Give the ticket a title of at most {MaxTitleLength} characters.");

            var bodyError = ValidateBody(form.Body, form.Image, out var body);
            if (bodyError is not null) return Fail(bodyError);

            if (await _context.SupportTickets.AsNoTracking().AnyAsync(t =>
                    t.GuestEmail == email && t.Status == TicketStatus.Open))
                return Fail("You already have an open ticket. Use the link we emailed you, " +
                    "or ask for a new link below.");

            // Capacity is checked before the screenshot upload, not only
            // inside the insert transaction: a full queue must not still
            // accept 5MB uploads to Cloudinary just to refuse them. The
            // serializable recount below stays the real gate.
            if (await _context.SupportTickets.AsNoTracking()
                    .CountAsync(t => t.UserId == null && t.Status == TicketStatus.Open)
                >= MaxOpenGuestTickets)
                return Fail("Guest support is full right now. Please try again later, " +
                    "or reach us from the contact page.");

            // The link email is reserved up front: a ticket whose link
            // can never be sent would only squat one of the 50 slots.
            if (!TryReserveGuestEmail())
                return Fail("Guest support is busy right now. Please try again later, " +
                    "or reach us from the contact page.");

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image);
            if (uploadError is not null)
            {
                RefundGuestEmail();
                return Fail(uploadError);
            }

            var token = NewGuestToken();
            var now = DateTime.UtcNow;
            var ticket = new SupportTicket
            {
                UserId = null,
                GuestName = name,
                GuestEmail = email,
                GuestTokenHash = HashToken(token),
                Title = title,
                Category = TicketCategory.Account,
                TournamentId = null,
                Status = TicketStatus.Open,
                CreatedAt = now,
                LastMessageAt = now,
                UnreadForAdmin = true,
                Messages = new List<SupportTicketMessage>
                {
                    new()
                    {
                        SenderUserId = null,
                        FromAdmin = false,
                        Body = body,
                        ImageUrl = imageUrl,
                        ImagePublicId = publicId,
                        SentAt = now,
                    }
                }
            };

            // The 50 cap is a count, so the count and the insert have to be
            // one serializable step or two creates at 49 both walk through.
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            try
            {
                var openGuests = await _context.SupportTickets
                    .CountAsync(t => t.UserId == null && t.Status == TicketStatus.Open);
                if (openGuests >= MaxOpenGuestTickets)
                {
                    await transaction.RollbackAsync();
                    RefundGuestEmail();
                    await DeleteQuietlyAsync(publicId);
                    return Fail("Guest support is full right now. Please try again later, " +
                        "or reach us from the contact page.");
                }

                _context.SupportTickets.Add(ticket);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync();
                RefundGuestEmail();
                _context.Entry(ticket).State = EntityState.Detached;
                await DeleteQuietlyAsync(publicId);
                // A deadlock is the cap race losing, not a duplicate email.
                if (IsDeadlock(ex))
                    return Fail("Guest support is busy right now. Please try again in a moment.");
                return Fail("You already have an open ticket. Use the link we emailed you, " +
                    "or ask for a new link below.");
            }

            SendGuestEmailInBackground(email,
                EmailTemplates.GuestTicketOpened(title, GuestTicketUrl(token)));

            // Success only: the link travels by email, never in a response
            // a bot or a shared screen could read.
            return new TicketResponseDTO { IsSuccess = true, Message = GuestOpenedMessage };
        }

        public async Task<TicketResponseDTO> GetGuestAsync(string token)
        {
            var ticket = await LoadGuestAsync(token);
            if (ticket is null) return NotFound();

            if (ticket.UnreadForUser)
            {
                ticket.UnreadForUser = false;
                await _context.SaveChangesAsync();
            }

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket loaded.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketResponseDTO> ReplyGuestAsync(string token, ReplyTicketForm form)
        {
            var ticket = await LoadGuestAsync(token);
            if (ticket is null) return NotFound();

            var bodyError = ValidateBody(form.Body, form.Image, out var body);
            if (bodyError is not null) return Fail(bodyError);

            var count = await _context.SupportTicketMessages
                .CountAsync(m => m.SupportTicketId == ticket.Id);
            if (count >= MaxMessagesPerTicket)
                return Fail($"This ticket has reached {MaxMessagesPerTicket} messages. " +
                    "Close it and open a new one.");

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image);
            if (uploadError is not null) return Fail(uploadError);

            // Closing deletes a guest ticket, so an admin close during the
            // upload means the row is simply gone.
            var stillThere = await _context.SupportTickets.AsNoTracking()
                .AnyAsync(t => t.Id == ticket.Id && t.Status == TicketStatus.Open);
            if (!stillThere)
            {
                await DeleteQuietlyAsync(publicId);
                return NotFound();
            }

            var now = DateTime.UtcNow;
            _context.SupportTicketMessages.Add(new SupportTicketMessage
            {
                SupportTicketId = ticket.Id,
                SenderUserId = null,
                FromAdmin = false,
                Body = body,
                ImageUrl = imageUrl,
                ImagePublicId = publicId,
                SentAt = now,
            });
            ticket.LastMessageAt = now;
            ticket.UnreadForAdmin = true;
            ticket.UnreadForUser = false;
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

        public async Task<TicketResponseDTO> CloseGuestAsync(string token)
        {
            var ticket = await LoadGuestAsync(token);
            if (ticket is null) return NotFound();
            return await DeleteGuestTicketAsync(ticket);
        }

        public async Task<TicketResponseDTO> ResendGuestLinkAsync(ResendGuestLinkForm form)
        {
            // One answer whether or not a ticket exists, like forgot
            // password: the endpoint must not confirm an open ticket.
            const string answer = "If an open ticket exists for that email, " +
                "a new link is on its way.";

            if (!string.IsNullOrWhiteSpace(form.Website))
                return new TicketResponseDTO { IsSuccess = true, Message = answer };

            var email = NormalizeEmail(form.Email);
            if (email is null || !TryConsumeResendBudget(email))
                return new TicketResponseDTO { IsSuccess = true, Message = answer };

            var ticket = await _context.SupportTickets
                .FirstOrDefaultAsync(t => t.GuestEmail == email && t.Status == TicketStatus.Open);
            // No email budget, no rotation: killing the old link for a
            // new one that cannot be sent would lock the guest out.
            if (ticket is not null && TryReserveGuestEmail())
            {
                // Rotating kills the old link the moment the new one is sent.
                var token = NewGuestToken();
                ticket.GuestTokenHash = HashToken(token);
                await _context.SaveChangesAsync();
                SendGuestEmailInBackground(email,
                    EmailTemplates.GuestTicketOpened(ticket.Title, GuestTicketUrl(token)));
            }

            return new TicketResponseDTO { IsSuccess = true, Message = answer };
        }

        private const string GuestOpenedMessage =
            "Ticket opened. We emailed you a private link to follow it and reply.";

        // The token is the credential: look its hash up, and a wrong token
        // answers exactly like a missing ticket.
        private async Task<SupportTicket?> LoadGuestAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return null;
            var hash = HashToken(token.Trim());
            return await _context.SupportTickets
                .FirstOrDefaultAsync(t => t.UserId == null
                    && t.Status == TicketStatus.Open
                    && t.GuestTokenHash == hash);
        }

        private async Task<TicketResponseDTO> DeleteGuestTicketAsync(SupportTicket ticket)
        {
            var snapshot = await ToDTOAsync(ticket);
            snapshot.Status = TicketStatus.Closed.ToString();

            var publicIds = await _context.SupportTicketMessages.AsNoTracking()
                .Where(m => m.SupportTicketId == ticket.Id && m.ImagePublicId != null)
                .Select(m => m.ImagePublicId!)
                .ToListAsync();

            // Messages cascade from the ticket.
            await _context.SupportTickets
                .Where(t => t.Id == ticket.Id)
                .ExecuteDeleteAsync();
            _context.Entry(ticket).State = EntityState.Detached;

            foreach (var publicId in publicIds)
                await DeleteQuietlyAsync(publicId);

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket closed and deleted.",
                Deleted = true,
                Ticket = snapshot,
            };
        }

        private static string? NormalizeEmail(string? raw)
        {
            var email = raw?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(email) || email.Length > 256) return null;
            return new EmailAddressAttribute().IsValid(email) ? email : null;
        }

        private static string NewGuestToken() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');

        private static string HashToken(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))
                .ToLowerInvariant();

        private static bool IsDeadlock(Exception ex)
        {
            for (var current = ex; current is not null; current = current.InnerException)
                if (current is SqlException { Number: 1205 }) return true;
            return false;
        }

        private static bool TryConsumeResendBudget(string email)
        {
            lock (ResendGate)
            {
                var now = DateTime.UtcNow;
                if (!ResendBudget.TryGetValue(email, out var sends))
                {
                    // Bound the map itself: a flood of distinct emails must
                    // not grow it without limit. Only expired entries go —
                    // clearing the whole map would cancel every active
                    // cooldown at once, which is the flood's whole point.
                    if (ResendBudget.Count > 10000)
                    {
                        foreach (var (key, stamps) in ResendBudget)
                        {
                            stamps.RemoveAll(t => t < now.AddHours(-1));
                            if (stamps.Count == 0)
                                ResendBudget.TryRemove(key, out _);
                        }
                    }
                    sends = new List<DateTime>();
                    ResendBudget[email] = sends;
                }
                sends.RemoveAll(t => t < now.AddHours(-1));
                if (sends.Count >= 5) return false;
                if (sends.Count > 0 && sends[^1] > now.AddMinutes(-1)) return false;
                sends.Add(now);
                return true;
            }
        }

        private static bool TryReserveGuestEmail()
        {
            lock (GuestEmailGate)
            {
                var today = DateTime.UtcNow.Date;
                if (_guestEmailDayUtc != today)
                {
                    _guestEmailDayUtc = today;
                    _guestEmailsToday = 0;
                }
                if (_guestEmailsToday >= MaxGuestEmailsPerDay) return false;
                _guestEmailsToday++;
                return true;
            }
        }

        private static void RefundGuestEmail()
        {
            lock (GuestEmailGate)
            {
                if (_guestEmailDayUtc == DateTime.UtcNow.Date && _guestEmailsToday > 0)
                    _guestEmailsToday--;
            }
        }

        // Best effort in the background, like the password-reset send: the
        // response never waits on Brevo, and a failure is logged, not
        // surfaced. The guest can always ask for a fresh link.
        private void SendGuestEmailInBackground(string email, (string Subject, string Html) mail)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
                    await emailService.SendEmailAsync(email, mail.Subject, mail.Html);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Sending a guest ticket email failed.");
                }
            });
        }

        private string ClientOrigin()
        {
            var origins = _configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
            var origin = origins?.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o));
            return (origin ?? "http://localhost:5173").TrimEnd('/');
        }

        // The token rides in the hash, which browsers never send to a
        // server: it stays out of proxy/access logs, and the page
        // strips it from the address bar (and history) on arrival.
        private string GuestTicketUrl(string token) =>
            $"{ClientOrigin()}/support/guest#{Uri.EscapeDataString(token)}";

        // Straight to the resend form: the reply email carries no ticket
        // link (only its hash is stored), so land the guest on the one
        // action that gets them back in.
        private string SupportUrl() => $"{ClientOrigin()}/support?resend=1";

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
            var guestCutoff = DateTime.UtcNow - GuestIdleRetention;
            // Long-closed registered tickets, and guest tickets idle for
            // 14 days (freeing their slot under the guest cap).
            var expired = await _context.SupportTickets
                .Where(t => (t.Status == TicketStatus.Closed && t.ClosedAt != null && t.ClosedAt < cutoff)
                    || (t.UserId == null && t.Status == TicketStatus.Open && t.LastMessageAt < guestCutoff))
                .OrderBy(t => t.LastMessageAt)
                .Take(PurgeBatch)
                .Select(t => t.Id)
                .ToListAsync();
            await DeleteTicketsAsync(expired);
        }

        // Keep only the newest few closed tickets per player. Without
        // this, create-close-create at the write rate limit stacks
        // thousands of 30-day rows from one account and buries the
        // admin queue under them. Runs on close (whoever closed it)
        // and on create, so an existing stack drains too.
        private async Task TrimClosedTicketsAsync(string? userId)
        {
            // Guest tickets have UserId null: without this guard a null
            // here would match (and delete) every guest ticket.
            if (string.IsNullOrEmpty(userId)) return;

            var excess = await _context.SupportTickets.AsNoTracking()
                .Where(t => t.UserId == userId && t.Status == TicketStatus.Closed)
                .OrderByDescending(t => t.ClosedAt)
                .ThenByDescending(t => t.Id)
                .Skip(MaxClosedTicketsPerUser)
                .Select(t => t.Id)
                .ToListAsync();
            await DeleteTicketsAsync(excess);
        }

        private async Task DeleteTicketsAsync(List<int> ids)
        {
            if (ids.Count == 0) return;

            var publicIds = await _context.SupportTicketMessages.AsNoTracking()
                .Where(m => ids.Contains(m.SupportTicketId) && m.ImagePublicId != null)
                .Select(m => m.ImagePublicId!)
                .ToListAsync();

            // Messages cascade from the ticket.
            await _context.SupportTickets
                .Where(t => ids.Contains(t.Id))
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
            var names = await NamesAsync(messages
                .Where(m => m.SenderUserId is not null).Select(m => m.SenderUserId!)
                .Append(ticket.UserId)
                .Where(id => id is not null).Select(id => id!)
                .Distinct().ToList());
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
                UserName = ticket.GuestName
                    ?? names.GetValueOrDefault(ticket.UserId ?? string.Empty, "Player"),
                IsGuest = ticket.UserId is null,
                GuestEmail = ticket.GuestEmail,
                CreatedAt = ticket.CreatedAt,
                LastMessageAt = ticket.LastMessageAt,
                ClosedAt = ticket.ClosedAt,
                UnreadForAdmin = ticket.UnreadForAdmin,
                UnreadForUser = ticket.UnreadForUser,
                MessageCount = messages.Count,
                Messages = messages.Select(m => new TicketMessageDTO
                {
                    Id = m.Id,
                    SenderUserId = m.SenderUserId ?? string.Empty,
                    SenderName = m.FromAdmin
                        ? "Admin"
                        : ticket.GuestName
                            ?? names.GetValueOrDefault(m.SenderUserId ?? string.Empty, "Player"),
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
