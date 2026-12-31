using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.DTOs.TicketDTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Validation;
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
    // and those are purged after 30 days by an hourly background
    // service in small batches (never inside a request, where deleting
    // a batch of screenshots could hold the response open), so the
    // table stays bounded. Guest tickets (for
    // someone who cannot sign in at all) are capped at 50 open in total,
    // reached through a secret emailed link, and deleted outright on
    // close; a guest ticket idle for 14 days is purged the same way.
    public class SupportTicketService : ISupportTicketService
    {
        private const int MaxTitleLength = 80;
        private const int MaxBodyLength = 2000;
        private const int MaxMessagesPerTicket = 50;
        private const int PageSize = 20;
        private const int PurgeBatch = 20;
        private const int MaxClosedTicketsPerUser = 3;
        private const int MaxGuestNameLength = 60;
        private static readonly TimeSpan ClosedRetention = TimeSpan.FromDays(30);
        private static readonly TimeSpan GuestIdleRetention = TimeSpan.FromDays(14);

        // Resend-link budget per email, in memory like the OTP budget:
        // one a minute, five an hour, so the endpoint cannot be used to
        // mail-bomb an inbox or rotate a victim's link in a loop.
        private static readonly ConcurrentDictionary<string, List<DateTime>> ResendBudget = new();
        private static readonly object ResendGate = new();
        private static DateTime _resendBudgetPrunedAtUtc;

        // Guest mail reserves against the shared EmailQuotaGuard
        // guest share (35/day by default), so a create/close loop
        // can waste guest mail, never the password-reset reserve.
        // Client-compressed screenshots are ~250 KB WebP, so 2 MB is
        // headroom; the cap bounds one upload's Cloudinary cost when
        // compression is bypassed (free tier is 25 credits/month).
        private const long MaxImageSize = 2 * 1024 * 1024;

        // Screenshot caps for the player/guest side (admin replies are
        // exempt -- staff answering many tickets must not hit a daily
        // wall, and their uploads are not the abuse vector): 5 images
        // per ticket and 5 per rolling day per account (per email for
        // guests). Registration needs no email confirmation, so
        // without these, throwaway accounts at the 20/min ticket-write
        // limit could each fill a ticket with 50 x 5 MB and drain the
        // Cloudinary quota in minutes. Five screenshots is plenty to
        // show a problem; text stays at the 50-message cap.
        private const int MaxImagesPerTicket = 5;
        private const int MaxImagesPerUserPerDay = 5;
        private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly AppDbContext _context;
        private readonly ISaveFileService _files;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IEmailQueue _emailQueue;
        private readonly IConfiguration _configuration;
        private readonly ILogger<SupportTicketService> _logger;
        private readonly IEmailQuotaGuard _quota;

        // Guest caps are configuration, not constants: 50 open
        // tickets (the owner's chosen cap) and a 35/day guest mail
        // share protect the shared Brevo quota on an ordinary day;
        // a 300-team tournament day raises both deliberately
        // alongside a paid mail plan — see OPS.md.
        private readonly int _maxOpenGuestTickets;

        public SupportTicketService(AppDbContext context, ISaveFileService files,
            IServiceScopeFactory scopeFactory, IEmailQueue emailQueue,
            IConfiguration configuration,
            ILogger<SupportTicketService> logger,
            IEmailQuotaGuard? quota = null)
        {
            _context = context;
            _files = files;
            _scopeFactory = scopeFactory;
            _emailQueue = emailQueue;
            _configuration = configuration;
            _logger = logger;
            _quota = quota ?? new EmailQuotaGuard(configuration);
            _maxOpenGuestTickets = ConfigInt(configuration,
                "SupportTickets:MaxOpenGuestTickets", 50, 1, 10000);
        }

        private static int ConfigInt(IConfiguration configuration, string key,
            int fallback, int min, int max) =>
            int.TryParse(configuration[key], out var value)
                ? Math.Clamp(value, min, max)
                : fallback;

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
            if (dirty) await SaveIgnoringConcurrencyAsync();

            return new MyTicketResponseDTO
            {
                Open = open is null ? null : await ToDTOAsync(open),
                LatestClosed = closed is null ? null : await ToDTOAsync(closed),
            };
        }

        public async Task<TicketResponseDTO> CreateAsync(string userId, CreateTicketForm form,
            CancellationToken cancellationToken = default)
        {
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

            // Trim any closed stack built up before the cap existed —
            // after validation, so a refused create (bad title, a
            // ticket already open) does not delete the player's
            // retained closed tickets as a side effect.
            await TrimClosedTicketsAsync(userId);

            if (form.Image is not null
                && await ImageCapRefusalAsync(null, userId, null) is { } capRefusal)
                return Fail(capRefusal);

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image, cancellationToken);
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
            catch (Exception ex)
            {
                _context.Entry(ticket).State = EntityState.Detached;
                await DeleteQuietlyAsync(publicId);
                // Two creates racing: the filtered unique index let one
                // win. Anything else is a real failure, not a duplicate.
                if (IsUniqueViolation(ex))
                    return Fail("You already have an open ticket. Add to it, or close it first.");
                throw;
            }

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket opened. We will reply here.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketResponseDTO> ReplyAsync(
            int ticketId, string userId, bool isMainAdmin, ReplyTicketForm form,
            CancellationToken cancellationToken = default)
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

            // Owner only: an admin replying here is exempt (see caps).
            if (form.Image is not null && ticket.UserId == userId
                && await ImageCapRefusalAsync(ticket.Id, userId, null) is { } capRefusal)
                return Fail(capRefusal);

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image, cancellationToken);
            if (uploadError is not null) return Fail(uploadError);

            // The upload can take a while; the other side may have closed
            // (or deleted) the ticket meanwhile, and a parallel reply may
            // have taken the last message slot. Reload inside a
            // transaction and re-check status and count before posting;
            // the RowVersion makes a racing close/reply lose cleanly,
            // and one retry absorbs the common two-replies-at-once case.
            var fromAdmin = false;
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await using var transaction =
                        await _context.Database.BeginTransactionAsync();
                    _context.ChangeTracker.Clear();
                    var fresh = await LoadAccessibleAsync(ticket.Id, userId, isMainAdmin);
                    if (fresh is null)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return NotFound();
                    }
                    if (fresh.Status == TicketStatus.Closed)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return Fail("This ticket is closed, so it is read-only. Open a new one if you still need help.");
                    }
                    var freshCount = await _context.SupportTicketMessages
                        .CountAsync(m => m.SupportTicketId == fresh.Id);
                    if (freshCount >= MaxMessagesPerTicket)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return Fail($"This ticket has reached {MaxMessagesPerTicket} messages. Close it and open a new one.");
                    }
                    // Rechecked inside the transaction: parallel replies
                    // at the cap edge both passed the pre-upload check.
                    if (publicId is not null && fresh.UserId == userId
                        && await ImageCapRefusalAsync(fresh.Id, userId, null) is { } freshCap)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return Fail(freshCap);
                    }

                    fromAdmin = fresh.UserId != userId;
                    var now = DateTime.UtcNow;
                    _context.SupportTicketMessages.Add(new SupportTicketMessage
                    {
                        SupportTicketId = fresh.Id,
                        SenderUserId = userId,
                        FromAdmin = fromAdmin,
                        Body = body,
                        ImageUrl = imageUrl,
                        ImagePublicId = publicId,
                        SentAt = now,
                    });
                    fresh.LastMessageAt = now;
                    if (fromAdmin)
                    {
                        // A guest's unread flag is claimed atomically
                        // after commit (below) so two parallel admin
                        // replies send one email, not two.
                        if (fresh.GuestEmail is null) fresh.UnreadForUser = true;
                        fresh.UnreadForAdmin = false;
                    }
                    else
                    {
                        fresh.UnreadForAdmin = true;
                        fresh.UnreadForUser = false;
                    }
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                    ticket = fresh;
                    break;
                }
                catch (Exception ex) when (attempt == 0 && IsDeadlock(ex))
                {
                    // Deadlock victim against a purge/delete batch: the
                    // transaction rolled back, nothing posted, so one
                    // retry on a clear tracker is safe. The uploaded
                    // image is kept for the retry.
                    _context.ChangeTracker.Clear();
                }
                catch (DbUpdateConcurrencyException) when (attempt == 0)
                {
                    _context.ChangeTracker.Clear();
                }
                catch (DbUpdateConcurrencyException)
                {
                    await DeleteQuietlyAsync(publicId);
                    return Fail("This ticket just changed. Refresh and try again.");
                }
                catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
                {
                    // The guest closed (deleted) the ticket under us.
                    await DeleteQuietlyAsync(publicId);
                    return NotFound();
                }
                catch
                {
                    await DeleteQuietlyAsync(publicId);
                    throw;
                }
            }

            // A guest has no badge to notice: tell them by email, pointing
            // at the original link (only its hash is stored, so no new
            // link can be minted here — resend covers a lost one). The
            // unread flag is the claim: only the reply that flips it
            // from read to unread sends, so one email per unread stretch
            // even when two admin replies land at the same moment.
            if (fromAdmin && ticket.GuestEmail is not null)
            {
                var claimed = await _context.SupportTickets
                    .Where(t => t.Id == ticket.Id && !t.UnreadForUser)
                    .ExecuteUpdateAsync(set =>
                        set.SetProperty(t => t.UnreadForUser, true));
                if (claimed == 1)
                {
                    ticket.UnreadForUser = true;
                    if (TryReserveGuestEmail())
                        SendGuestEmailInBackground(ticket.GuestEmail,
                            EmailTemplates.GuestTicketAdminReplied(ticket.Title, SupportUrl()));
                    else
                        _logger.LogWarning(
                            "Guest email daily budget spent; admin-reply notice skipped.");
                }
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
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return Fail("This ticket just changed. Refresh and try again.");
            }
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
            // (Expired guest rows are already excluded by ScopedQueryAsync.)
        }

        public async Task<TicketResponseDTO> GetForAdminAsync(int ticketId, string userId, bool isMainAdmin)
        {
            var ticket = await LoadAccessibleAsync(ticketId, userId, isMainAdmin, adminOnly: true);
            if (ticket is null) return NotFound();

            if (ticket.UnreadForAdmin)
            {
                ticket.UnreadForAdmin = false;
                await SaveIgnoringConcurrencyAsync();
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
            var cutoff = GuestIdleCutoff();
            return new TicketCountDTO
            {
                OpenCount = await scoped.CountAsync(t => t.Status == TicketStatus.Open
                    && !(t.UserId == null && t.LastMessageAt < cutoff))
            };
        }


        // ---- Guest tickets -------------------------------------------------
        // For someone who cannot sign in at all. No account, so the bounds
        // are the protection: at most 50 open in total, one per email, a
        // honeypot and the write rate limit, and deletion the moment the
        // ticket closes. The secret link is the only credential.

        public async Task<TicketResponseDTO> CreateGuestAsync(CreateGuestTicketForm form,
            CancellationToken cancellationToken = default)
        {
            // Honeypot first, same as feedback: a filled trap gets the exact
            // answer a real ticket gets, and nothing is written or emailed.
            if (!string.IsNullOrWhiteSpace(form.Website))
                return new TicketResponseDTO { IsSuccess = true, Message = GuestOpenedMessage };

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

            if (form.Image is not null
                && await ImageCapRefusalAsync(null, null, email) is { } capRefusal)
                return Fail(capRefusal);

            var idleCutoff = GuestIdleCutoff();
            // An expired ticket for this email is deleted now rather than
            // left for the purge: the filtered unique index still sees
            // the row and would refuse the fresh insert as a duplicate.
            var expiredIds = await _context.SupportTickets.AsNoTracking()
                .Where(t => t.GuestEmail != null && t.GuestEmail == email && t.Status == TicketStatus.Open
                            && t.LastMessageAt < idleCutoff)
                .Select(t => t.Id)
                .ToListAsync();
            await DeleteTicketsAsync(expiredIds);
            if (await _context.SupportTickets.AsNoTracking().AnyAsync(t =>
                    t.GuestEmail != null && t.GuestEmail == email && t.Status == TicketStatus.Open
                    && t.LastMessageAt >= idleCutoff))
                return Fail("You already have an open ticket. Use the link we emailed you, " +
                    "or ask for a new link below.");

            // Capacity is checked before the screenshot upload, not only
            // inside the insert transaction: a full queue must not still
            // accept 2MB uploads to Cloudinary just to refuse them. The
            // recount under the create lock below stays the real gate.
            if (await _context.SupportTickets.AsNoTracking()
                    .CountAsync(t => t.UserId == null && t.Status == TicketStatus.Open
                                     && t.LastMessageAt >= idleCutoff)
                >= _maxOpenGuestTickets)
                return Fail("Guest support is full right now. Please try again later, " +
                    "or reach us from the contact page.");

            // The link email is reserved up front: a ticket whose link
            // can never be sent would only squat one of the 50 slots.
            if (!TryReserveGuestEmail())
                return Fail("Guest support is busy right now. Please try again later, " +
                    "or reach us from the contact page.");

            string? imageUrl;
            string? publicId;
            string? uploadError;
            try
            {
                (imageUrl, publicId, uploadError) =
                    await SaveImageAsync(form.Image, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The email reservation above must not leak with the
                // abandoned upload, or disconnects drain the daily cap.
                RefundGuestEmail();
                throw;
            }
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

            // The 50 cap is a count, so the count and the insert have to
            // be one atomic step or two creates at 49 both walk through.
            // A serializable count+insert deadlocks instead: two guests
            // take range locks on the same index span, then both try to
            // insert into it (SQL 1205), even with the queue nearly
            // empty. An application lock serializes just guest creates
            // at ReadCommitted, with no range locks to collide.
            // Begun inside the try: if taking a pooled connection itself
            // fails under load, the catch below still refunds the email
            // reservation and deletes the uploaded screenshot instead of
            // leaking both.
            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction = null;
            try
            {
                transaction = await _context.Database.BeginTransactionAsync();
                if (_context.Database.IsSqlServer()
                    && !await TryAcquireGuestCreateLockAsync())
                {
                    await transaction.RollbackAsync();
                    RefundGuestEmail();
                    await DeleteQuietlyAsync(publicId);
                    return Fail("Guest support is busy right now. Please try again in a moment.");
                }

                var openGuests = await _context.SupportTickets
                    .CountAsync(t => t.UserId == null && t.Status == TicketStatus.Open
                                     && t.LastMessageAt >= idleCutoff);
                if (openGuests >= _maxOpenGuestTickets)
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
            catch (Exception ex)
            {
                // Whatever failed — duplicate, deadlock, timeout, a
                // dropped connection — the uploaded screenshot and the
                // reserved email must not leak with it.
                try
                {
                    if (transaction is not null) await transaction.RollbackAsync();
                }
                catch { /* already gone */ }
                RefundGuestEmail();
                _context.Entry(ticket).State = EntityState.Detached;
                await DeleteQuietlyAsync(publicId);
                if (IsUniqueViolation(ex))
                    return Fail("You already have an open ticket. Use the link we emailed you, " +
                        "or ask for a new link below.");
                if (IsDeadlock(ex))
                    return Fail("Guest support is busy right now. Please try again in a moment.");
                throw;
            }
            finally
            {
                if (transaction is not null) await transaction.DisposeAsync();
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
                await SaveIgnoringConcurrencyAsync();
            }

            return new TicketResponseDTO
            {
                IsSuccess = true,
                Message = "Ticket loaded.",
                Ticket = await ToDTOAsync(ticket),
            };
        }

        public async Task<TicketResponseDTO> ReplyGuestAsync(string token, ReplyTicketForm form,
            CancellationToken cancellationToken = default)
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

            if (form.Image is not null
                && await ImageCapRefusalAsync(ticket.Id, null, ticket.GuestEmail) is { } capRefusal)
                return Fail(capRefusal);

            var (imageUrl, publicId, uploadError) = await SaveImageAsync(form.Image, cancellationToken);
            if (uploadError is not null) return Fail(uploadError);

            // Closing deletes a guest ticket, so an admin close during
            // the upload means the row is simply gone; a parallel reply
            // may also have taken the last message slot. Reload inside
            // a transaction and re-check, with one retry on a RowVersion
            // clash, same as the registered reply path.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await using var transaction =
                        await _context.Database.BeginTransactionAsync();
                    _context.ChangeTracker.Clear();
                    var fresh = await LoadGuestAsync(token);
                    if (fresh is null)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return NotFound();
                    }
                    var freshCount = await _context.SupportTicketMessages
                        .CountAsync(m => m.SupportTicketId == fresh.Id);
                    if (freshCount >= MaxMessagesPerTicket)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return Fail($"This ticket has reached {MaxMessagesPerTicket} messages. " +
                            "Close it and open a new one.");
                    }
                    if (publicId is not null
                        && await ImageCapRefusalAsync(fresh.Id, null, fresh.GuestEmail) is { } freshCap)
                    {
                        await DeleteQuietlyAsync(publicId);
                        return Fail(freshCap);
                    }

                    var now = DateTime.UtcNow;
                    _context.SupportTicketMessages.Add(new SupportTicketMessage
                    {
                        SupportTicketId = fresh.Id,
                        SenderUserId = null,
                        FromAdmin = false,
                        Body = body,
                        ImageUrl = imageUrl,
                        ImagePublicId = publicId,
                        SentAt = now,
                    });
                    fresh.LastMessageAt = now;
                    fresh.UnreadForAdmin = true;
                    fresh.UnreadForUser = false;
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                    ticket = fresh;
                    break;
                }
                catch (Exception ex) when (attempt == 0 && IsDeadlock(ex))
                {
                    // Deadlock victim against a purge/delete batch: the
                    // transaction rolled back, nothing posted, so one
                    // retry on a clear tracker is safe. The uploaded
                    // image is kept for the retry.
                    _context.ChangeTracker.Clear();
                }
                catch (DbUpdateConcurrencyException) when (attempt == 0)
                {
                    _context.ChangeTracker.Clear();
                }
                catch (DbUpdateConcurrencyException)
                {
                    await DeleteQuietlyAsync(publicId);
                    return Fail("This ticket just changed. Refresh and try again.");
                }
                catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
                {
                    await DeleteQuietlyAsync(publicId);
                    return NotFound();
                }
                catch
                {
                    await DeleteQuietlyAsync(publicId);
                    throw;
                }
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

        public async Task<TicketResponseDTO> ResendGuestLinkAsync(
            ResendGuestLinkForm form, CancellationToken cancellationToken = default)
        {
            // One answer whether or not a ticket exists, like forgot
            // password: the endpoint must not confirm an open ticket.
            // Same for the clock: a hit waits on Brevo while a miss
            // (no ticket, budget spent, expired, honeypot) would return
            // at once, so every path is padded to the same floor —
            // otherwise response time alone enumerates which emails
            // hold an open guest ticket, 10 tries an hour per address.
            const string answer = "If an open ticket exists for that email, " +
                "a new link is on its way.";
            var started = Stopwatch.StartNew();
            async Task<TicketResponseDTO> AnswerAsync()
            {
                var remaining = TimeSpan.FromMilliseconds(400) - started.Elapsed;
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining, cancellationToken);
                return new TicketResponseDTO { IsSuccess = true, Message = answer };
            }

            if (!string.IsNullOrWhiteSpace(form.Website))
                return await AnswerAsync();

            var email = NormalizeEmail(form.Email);
            if (email is null || !TryConsumeResendBudget(email))
                return await AnswerAsync();

            var idleCutoff = GuestIdleCutoff();
            var ticket = await _context.SupportTickets
                .FirstOrDefaultAsync(t => t.GuestEmail != null && t.GuestEmail == email && t.Status == TicketStatus.Open
                                          && t.LastMessageAt >= idleCutoff);
            // No email budget, no rotation: killing the old link for a
            // new one that cannot be sent would lock the guest out.
            if (ticket is not null && ticket.GuestTokenHash is not null
                && TryReserveGuestEmail())
            {
                // Claim the rotation first, conditionally on the hash
                // just read, and only then send. Sending first and
                // rotating after (the old order) mailed a link that a
                // parallel resend/reply/close could kill before the
                // rotation saved — the guest clicked a dead link while
                // the winner's mail sat elsewhere in the inbox. The
                // conditional update is the claim: of two parallel
                // resends exactly one rotates, the loser sends nothing,
                // and a reply racing us no longer loses the rotation
                // to a RowVersion clash. If the send then fails, the
                // previous hash is restored — conditionally again, so
                // a newer rotation that landed meanwhile is never
                // clobbered; in that case that link is the live one.
                // Awaited here; AnswerAsync pads every path to the same
                // floor so the wait does not betray the hit.
                var previousHash = ticket.GuestTokenHash;
                var token = NewGuestToken();
                var newHash = HashToken(token);
                var claimed = await _context.SupportTickets
                    .Where(t => t.Id == ticket.Id
                                && t.Status == TicketStatus.Open
                                && t.GuestTokenHash == previousHash)
                    .ExecuteUpdateAsync(set =>
                        set.SetProperty(t => t.GuestTokenHash, newHash));
                if (claimed != 1)
                {
                    RefundGuestEmail();
                    return await AnswerAsync();
                }
                // The tracked copy still holds the old hash/RowVersion;
                // nothing in this request may save it back over the claim.
                _context.Entry(ticket).State = EntityState.Detached;

                var mail = EmailTemplates.GuestTicketOpened(ticket.Title, GuestTicketUrl(token));
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
                    await emailService.SendEmailAsync(email, mail.Subject, mail.Html);
                }
                catch (Exception ex)
                {
                    RefundGuestEmail();
                    _logger.LogError(ex, "Sending a guest ticket resend link failed.");
                    try
                    {
                        await _context.SupportTickets
                            .Where(t => t.Id == ticket.Id
                                        && t.GuestTokenHash == newHash)
                            .ExecuteUpdateAsync(set =>
                                set.SetProperty(t => t.GuestTokenHash, previousHash));
                    }
                    catch (Exception restoreEx)
                    {
                        // The old link stays dead and the new one was
                        // never delivered; a fresh resend (budget
                        // permitting) is the way back, as before.
                        _logger.LogError(restoreEx,
                            "Restoring the previous guest link after a failed resend failed; ticket {TicketId}.",
                            ticket.Id);
                    }
                    return await AnswerAsync();
                }
            }

            return await AnswerAsync();
        }

        private const string GuestOpenedMessage =
            "Ticket opened. We emailed you a private link to follow it and reply.";

        // The token is the credential: look its hash up, and a wrong token
        // answers exactly like a missing ticket.
        // Idle past retention means expired, purge or no purge: the
        // hourly background delete is storage cleanup, not the moment
        // the ticket stops existing for its holder and the counters.
        private static DateTime GuestIdleCutoff() => DateTime.UtcNow - GuestIdleRetention;

        private async Task<SupportTicket?> LoadGuestAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return null;
            var hash = HashToken(token.Trim());
            var cutoff = GuestIdleCutoff();
            return await _context.SupportTickets
                .FirstOrDefaultAsync(t => t.UserId == null
                    && t.Status == TicketStatus.Open
                    && t.LastMessageAt >= cutoff
                    && t.GuestTokenHash != null && t.GuestTokenHash == hash);
        }

        private async Task<TicketResponseDTO> DeleteGuestTicketAsync(SupportTicket ticket)
        {
            var snapshot = await ToDTOAsync(ticket);
            snapshot.Status = TicketStatus.Closed.ToString();

            await DeleteTicketsAsync(new List<int> { ticket.Id });
            _context.Entry(ticket).State = EntityState.Detached;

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
            // Domain dot required: "player@gmail" passes EmailAddress
            // but can never receive the secret link, leaving a ghost
            // ticket squatting a slot for the full 14 idle days.
            return new EmailDomainAttribute().IsValid(email) ? email : null;
        }

        private static string NewGuestToken() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');

        private static string HashToken(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))
                .ToLowerInvariant();

        private static bool IsDeadlock(Exception ex) => IsSqlError(ex, 1205);

        // 2601/2627: unique index / unique constraint. Only these mean
        // "duplicate" — any other DbUpdateException is a real failure
        // and must not be reported as one. The message check covers
        // the SQLite test database, which has no SqlException.
        private static bool IsUniqueViolation(Exception ex) =>
            IsSqlError(ex, 2601, 2627)
            || HasInnerMessage(ex, "UNIQUE constraint failed");

        // 547: foreign-key conflict — the ticket row was deleted under
        // a reply that had already loaded it.
        private static bool IsForeignKeyViolation(Exception ex) =>
            IsSqlError(ex, 547)
            || HasInnerMessage(ex, "FOREIGN KEY constraint failed");

        private static bool IsSqlError(Exception ex, params int[] numbers)
        {
            for (var current = ex; current is not null; current = current.InnerException)
                if (current is SqlException sql && numbers.Contains(sql.Number))
                    return true;
            return false;
        }

        private static bool HasInnerMessage(Exception ex, string fragment)
        {
            for (var current = ex; current is not null; current = current.InnerException)
                if (current.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // Serializes guest-ticket creation so the 50-cap count and the
        // insert are atomic without serializable range locks (which
        // deadlock two concurrent guests against each other). The lock
        // is transaction-owned, so commit/rollback always releases it.
        // SQL Server only; the caller guards on the provider.
        private async Task<bool> TryAcquireGuestCreateLockAsync()
        {
            var connection = _context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction =
                _context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText =
                "DECLARE @result int; " +
                "EXEC @result = sp_getapplock @Resource = @resource, " +
                "@LockMode = 'Exclusive', @LockOwner = 'Transaction', " +
                "@LockTimeout = 10000; SELECT @result;";
            var resource = command.CreateParameter();
            resource.ParameterName = "@resource";
            resource.Value = "clutched-guest-ticket-create";
            command.Parameters.Add(resource);
            // Outlive the 10s lock wait (see TournamentBracketLock).
            command.CommandTimeout = 25;
            var result = await command.ExecuteScalarAsync();
            return result is int code && code >= 0;
        }

        // Clearing an unread flag on view must never 500 because the
        // other side replied at the same moment; the flag simply gets
        // cleared on the next view instead.
        private async Task SaveIgnoringConcurrencyAsync()
        {
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                _context.ChangeTracker.Clear();
            }
        }

        private static bool TryConsumeResendBudget(string email)
        {
            lock (ResendGate)
            {
                var now = DateTime.UtcNow;
                if (!ResendBudget.TryGetValue(email, out var sends))
                {
                    // Bound the map itself: a flood of distinct emails
                    // must not grow it without limit. Only expired
                    // entries go — clearing the whole map would cancel
                    // every active cooldown at once, which is the
                    // flood's whole point. Pruning alone was not a
                    // bound: inside the hour nothing is expired, so
                    // the map still grew past the threshold with every
                    // new address. At the cap a new address is refused
                    // (the generic answer, no mail) until entries age
                    // out; addresses already tracked keep their budget.
                    // The prune is throttled so a flood at the cap does
                    // not rescan 10,000 lists under the gate per request.
                    if (ResendBudget.Count >= 10000)
                    {
                        if (now - _resendBudgetPrunedAtUtc >= TimeSpan.FromMinutes(1))
                        {
                            _resendBudgetPrunedAtUtc = now;
                            foreach (var (key, stamps) in ResendBudget)
                            {
                                stamps.RemoveAll(t => t < now.AddHours(-1));
                                if (stamps.Count == 0)
                                    ResendBudget.TryRemove(key, out _);
                            }
                        }
                        if (ResendBudget.Count >= 10000)
                            return false;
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

        private bool TryReserveGuestEmail() =>
            _quota.TryReserve(EmailQuotaCategory.GuestTicket);

        private void RefundGuestEmail() =>
            _quota.Refund(EmailQuotaCategory.GuestTicket);

        // Best effort in the background, like the password-reset send: the
        // response never waits on Brevo, and a failure is logged, not
        // surfaced. The guest can always ask for a fresh link. The
        // bounded queue drains in order, so the ticket link lands
        // before any admin-replied notice queued after it. A full
        // queue drops the mail and refunds the daily-budget
        // reservation the caller made for it, so a dropped send does
        // not spend quota no mail used.
        private void SendGuestEmailInBackground(string email, (string Subject, string Html) mail)
        {
            if (!_emailQueue.TryEnqueue(
                    new SendEmailJob(email, mail.Subject, mail.Html,
                        OnFailure: RefundGuestEmail)))
            {
                RefundGuestEmail();
                _logger.LogError(
                    "Email queue full; guest ticket email dropped.");
            }
        }

        private string ClientOrigin()
        {
            // Explicit Client:BaseUrl wins: the CORS list is about which
            // origins may call the API, and its first entry is not
            // necessarily the public site a guest should land on. The CORS
            // fallback keeps existing deployments working untouched.
            var configured = _configuration["Client:BaseUrl"];
            if (!string.IsNullOrWhiteSpace(configured))
                return configured.Trim().TrimEnd('/');

            var origins = _configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
            var origin = origins?.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o));
            return (origin ?? "http://localhost:5173").Trim().TrimEnd('/');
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
            // Expired guest tickets are gone from the queue and the badge
            // count the moment they pass retention, not at the next purge.
            var cutoff = GuestIdleCutoff();
            var live = _context.SupportTickets.AsNoTracking()
                .Where(t => !(t.UserId == null && t.Status == TicketStatus.Open
                              && t.LastMessageAt < cutoff));
            if (isMainAdmin)
                return live;

            var managedIds = await _context.TournamentAdmins.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Select(a => a.TournamentId)
                .ToListAsync();
            if (managedIds.Count == 0) return null;

            return live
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
            if (ticket.UserId == null && ticket.Status == TicketStatus.Open
                && ticket.LastMessageAt < GuestIdleCutoff())
            {
                _context.Entry(ticket).State = EntityState.Detached;
                return null;
            }

            if (!adminOnly && ticket.UserId == userId) return ticket;
            if (isMainAdmin) return ticket;
            if (ticket.TournamentId is not null &&
                await _context.TournamentAdmins.AsNoTracking().AnyAsync(a =>
                    a.TournamentId == ticket.TournamentId && a.UserId == userId))
                return ticket;

            _context.Entry(ticket).State = EntityState.Detached;
            return null;
        }

        // Retention purge, run hourly by TicketPurgeBackgroundService —
        // never inside a request. Bounded batches (a few per run, so a
        // backlog after a tournament drains over hours, not in one
        // burst); screenshot assets are bulk-deleted with the rows.
        public async Task PurgeExpiredAsync(CancellationToken cancellationToken = default)
        {
            for (var round = 0; round < 4; round++)
            {
                // Shutdown stops the purge between batches (and the
                // token reaches the queries/deletes below, so a batch
                // in flight rolls back whole rather than holding the
                // host open); the next start retries what is left.
                cancellationToken.ThrowIfCancellationRequested();
                var cutoff = DateTime.UtcNow - ClosedRetention;
                var guestCutoff = DateTime.UtcNow - GuestIdleRetention;
                // Long-closed registered tickets, and guest tickets idle
                // for 14 days (freeing their slot under the guest cap).
                // Two queries, not one OR: the OR shape could use
                // neither the (Status, ClosedAt) nor the
                // (Status, LastMessageAt) index and scanned the table
                // every hour. Each side now seeks its own index,
                // oldest first; the merge keeps the batch bound and
                // the oldest-first order across both kinds.
                var closed = await _context.SupportTickets.AsNoTracking()
                    .Where(t => t.Status == TicketStatus.Closed
                        && t.ClosedAt != null && t.ClosedAt < cutoff)
                    .OrderBy(t => t.ClosedAt)
                    .Take(PurgeBatch)
                    .Select(t => new { t.Id, At = t.ClosedAt!.Value })
                    .ToListAsync(cancellationToken);
                var idleGuests = await _context.SupportTickets.AsNoTracking()
                    .Where(t => t.UserId == null && t.Status == TicketStatus.Open
                        && t.LastMessageAt < guestCutoff)
                    .OrderBy(t => t.LastMessageAt)
                    .Take(PurgeBatch)
                    .Select(t => new { t.Id, At = t.LastMessageAt })
                    .ToListAsync(cancellationToken);
                var expired = closed.Concat(idleGuests)
                    .OrderBy(t => t.At)
                    .Take(PurgeBatch)
                    .Select(t => t.Id)
                    .ToList();
                await DeleteTicketsAsync(expired, cancellationToken);
                if (expired.Count < PurgeBatch) break;
            }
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

        // Rows first, assets after commit: deleting assets first would
        // leave a live ticket with broken screenshots if the SQL delete
        // then failed, while the reverse only risks orphaned assets —
        // bounded, and the failed ids are logged for manual cleanup.
        private async Task DeleteTicketsAsync(
            List<int> ids, CancellationToken cancellationToken = default)
        {
            if (ids.Count == 0) return;

            // One deadlock retry, like the reply paths: the delete
            // touches ticket rows a reply may hold (and vice versa),
            // and SQL Server picks a victim — without the retry the
            // hourly purge (or a guest close) surfaced that as a 500 /
            // a failed purge round for a race that resolves itself.
            // Safe to repeat whole: every statement is set-based by
            // id, a rolled-back attempt changed nothing, and an
            // attempt that somehow committed before reporting the
            // deadlock simply finds no rows the second time. The
            // screenshot ids are unioned across attempts so that
            // case still deletes the assets.
            var publicIds = new List<string>();
            for (var attempt = 0; ; attempt++)
            {
            try
            {
            await using (var transaction =
                await _context.Database.BeginTransactionAsync())
            {
                // Lock the open guest ticket rows before collecting
                // screenshot ids: a reply racing the delete either
                // committed before the lock (so its image is in the
                // snapshot) or blocks on the foreign-key check until
                // commit and then fails, which the reply path turns into
                // not-found plus image cleanup. Without the lock its
                // image could slip between snapshot and cascade,
                // orphaned. Only open guest rows are touched: closed
                // registered tickets in a purge batch are read-only
                // already, and updating them too widened the lock
                // footprint toward table-lock escalation and AB-BA
                // deadlocks against replies for no benefit.
                await _context.SupportTickets
                    .Where(t => ids.Contains(t.Id)
                                && t.UserId == null
                                && t.Status == TicketStatus.Open)
                    .ExecuteUpdateAsync(set =>
                        set.SetProperty(t => t.Status, TicketStatus.Closed),
                        cancellationToken);

                publicIds.AddRange(await _context.SupportTicketMessages.AsNoTracking()
                    .Where(m => ids.Contains(m.SupportTicketId) && m.ImagePublicId != null)
                    .Select(m => m.ImagePublicId!)
                    .ToListAsync(cancellationToken));

                // Messages cascade from the ticket.
                await _context.SupportTickets
                    .Where(t => ids.Contains(t.Id))
                    .ExecuteDeleteAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            break;
            }
            catch (Exception ex) when (attempt == 0 && IsDeadlock(ex)
                && !cancellationToken.IsCancellationRequested)
            {
                // Rolled back whole by the transaction dispose above;
                // the second attempt re-collects and re-deletes.
            }
            }

            await DeleteManyQuietlyAsync(publicIds.Distinct().ToList());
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

        // Null when this sender may still attach a screenshot. Both
        // counts are the player/guest side only (FromAdmin false),
        // so admin screenshots never spend the player's five — and
        // an admin answering tickets all day does not spend their
        // own daily budget for a ticket they open as a player.
        // The daily count is a rolling 24 hours across every ticket
        // the account (or guest email) has touched, closed ones
        // included while retained; deleted guest tickets fall out of
        // the count, which the per-IP image bucket backstops.
        private async Task<string?> ImageCapRefusalAsync(
            int? ticketId, string? userId, string? guestEmail)
        {
            if (ticketId is not null)
            {
                var inTicket = await _context.SupportTicketMessages.AsNoTracking()
                    .CountAsync(m => m.SupportTicketId == ticketId
                        && !m.FromAdmin && m.ImageUrl != null);
                if (inTicket >= MaxImagesPerTicket)
                    return $"This ticket already has {MaxImagesPerTicket} screenshots. " +
                        "Describe the rest in text, or close it and open a new one.";
            }

            var since = DateTime.UtcNow.AddDays(-1);
            int today;
            if (userId is not null)
            {
                today = await _context.SupportTicketMessages.AsNoTracking()
                    .CountAsync(m => m.SenderUserId == userId
                        && !m.FromAdmin && m.ImageUrl != null && m.SentAt >= since);
            }
            else if (guestEmail is not null)
            {
                today = await _context.SupportTicketMessages.AsNoTracking()
                    .CountAsync(m => !m.FromAdmin && m.ImageUrl != null
                        && m.SentAt >= since
                        && m.SupportTicket!.GuestEmail != null
                        && m.SupportTicket.GuestEmail == guestEmail);
            }
            else
            {
                return null;
            }

            return today >= MaxImagesPerUserPerDay
                ? $"You have already sent {MaxImagesPerUserPerDay} screenshots today. " +
                    "Describe the rest in text and try again tomorrow."
                : null;
        }

        private async Task<(string? Url, string? PublicId, string? Error)> SaveImageAsync(
            IFormFile? image, CancellationToken cancellationToken)
        {
            if (image is null) return (null, null, null);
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
                _logger.LogError(ex, "Ticket screenshot upload failed");
                return (null, null, "The screenshot could not be uploaded. Try again.");
            }
        }

        private async Task DeleteQuietlyAsync(string? publicId)
        {
            if (string.IsNullOrWhiteSpace(publicId)) return;
            try
            {
                if (!await _files.DeleteFileAsync(publicId, "image"))
                    _logger.LogWarning(
                        "Ticket screenshot {PublicId} was not deleted from Cloudinary",
                        publicId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete ticket screenshot {PublicId}", publicId);
            }
        }

        private async Task DeleteManyQuietlyAsync(List<string> publicIds)
        {
            if (publicIds.Count == 0) return;
            try
            {
                var failed = await _files.DeleteFilesAsync(publicIds, "image");
                if (failed.Count > 0)
                    _logger.LogWarning(
                        "Ticket screenshots not deleted from Cloudinary: {PublicIds}",
                        string.Join(", ", failed));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Could not bulk-delete ticket screenshots: {PublicIds}",
                    string.Join(", ", publicIds));
            }
        }

        private static TicketResponseDTO Fail(string message) =>
            new() { IsSuccess = false, Message = message };

        private static TicketResponseDTO NotFound() =>
            new() { IsSuccess = false, Message = "Ticket not found.", NotFound = true };
    }
}
