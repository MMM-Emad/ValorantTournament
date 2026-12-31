using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValorantTournament.Infrastructure.Services;
using System.Text.RegularExpressions;
using ValorantTournament.Application.DTOs;
using ValorantTournament.Application.DTOs.TournamentDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class TournamentService : ITournamentService
    {
        // A banner is a card image, so it is held to the same shape as a chat screenshot.
        // Client compresses banners to <=1280px WebP (~150 KB); 2 MB
        // server-side bounds one upload's Cloudinary cost and the
        // bandwidth every home-page visitor then pays for it.
        private const long MaxBannerSize = 2 * 1024 * 1024;
        private const int MaxRulesLength = 10000;
        private static readonly string[] AllowedBannerExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly AppDbContext _context;
        private readonly ISaveFileService _files;
        private readonly ILogger<TournamentService> _logger;

        public TournamentService(AppDbContext context, ISaveFileService files,
            ILogger<TournamentService> logger)
        {
            _context = context;
            _files = files;
            _logger = logger;
        }

        public Task<TournamentListResponseDTO> GetAllAsync(string? status) =>
            PublicReadCache.GetOrCreateAsync(
                $"tournaments:{(status ?? string.Empty).Trim().ToLowerInvariant()}",
                () => GetAllCoreAsync(status),
                result => result.IsSuccess);

        private async Task<TournamentListResponseDTO> GetAllCoreAsync(string? status)
        {
            var query = _context.Tournaments.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!TryParseStatus(status, out var parsed))
                    return new TournamentListResponseDTO { Message = "Unknown tournament status!" };

                query = query.Where(t => t.Status == parsed);
            }

            var rows = await query
                .OrderByDescending(t => t.RegistrationOpenAt)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count(team => team.Status == TeamStatus.Registered || team.Status == TeamStatus.WithdrawalRequested) })
                .ToListAsync();

            var champions = await ChampionNamesAsync(rows
                .Where(r => r.Tournament.Status == TournamentStatus.Finished)
                .Select(r => r.Tournament.Id)
                .ToList());

            return new TournamentListResponseDTO
            {
                IsSuccess = true,
                Tournaments = rows
                    .Select(r => ToDTO(r.Tournament, r.TeamCount,
                        champions.GetValueOrDefault(r.Tournament.Id)))
                    .ToList()
            };
        }

        public Task<TournamentResponseDTO> GetByIdAsync(int id) =>
            PublicReadCache.GetOrCreateAsync($"tournament:id:{id}",
                () => GetByIdCoreAsync(id),
                result => result.IsSuccess);

        private async Task<TournamentResponseDTO> GetByIdCoreAsync(int id)
        {
            var row = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Id == id)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count(team => team.Status == TeamStatus.Registered || team.Status == TeamStatus.WithdrawalRequested) })
                .FirstOrDefaultAsync();

            if (row is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Tournament = ToDTO(row.Tournament, row.TeamCount,
                    await ChampionNameAsync(row.Tournament))
            };
        }

        public Task<TournamentResponseDTO> GetBySlugAsync(string slug) =>
            PublicReadCache.GetOrCreateAsync(
                $"tournament:slug:{(slug ?? string.Empty).Trim().ToLowerInvariant()}",
                () => GetBySlugCoreAsync(slug),
                result => result.IsSuccess);

        private async Task<TournamentResponseDTO> GetBySlugCoreAsync(string? slug)
        {
            var clean = (slug ?? string.Empty).Trim().ToLowerInvariant();

            var row = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Slug == clean)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count(team => team.Status == TeamStatus.Registered || team.Status == TeamStatus.WithdrawalRequested) })
                .FirstOrDefaultAsync();

            // Links built before a slug was available fall back to the
            // numeric id (match/team pages do this), so accept that here
            // instead of answering "not found" for a real tournament.
            if (row is null && int.TryParse(clean, out var id))
            {
                row = await _context.Tournaments
                    .AsNoTracking()
                    .Where(t => t.Id == id)
                    .Select(t => new { Tournament = t, TeamCount = t.Teams.Count(team => team.Status == TeamStatus.Registered || team.Status == TeamStatus.WithdrawalRequested) })
                    .FirstOrDefaultAsync();
            }

            if (row is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Tournament = ToDTO(row.Tournament, row.TeamCount,
                    await ChampionNameAsync(row.Tournament))
            };
        }

        public async Task<TournamentResponseDTO> CreateAsync(CreateTournamentDTO createTournamentDTO, string userId)
        {
            var name = createTournamentDTO.Name.Trim();
            var slugSupplied = !string.IsNullOrWhiteSpace(createTournamentDTO.Slug);
            var slug = BuildSlug(slugSupplied ? createTournamentDTO.Slug! : name);

            if (slug.Length == 0 && slugSupplied)
                return new TournamentResponseDTO { Message = "The slug has to contain Latin letters or numbers!" };

            // A name that is Arabic only leaves nothing behind after the strip. The name is kept as
            // typed and the address gets a generated slug instead of the tournament being refused.
            if (slug.Length == 0)
                slug = "tournament-" + Guid.NewGuid().ToString("n")[..8];

            // An all-numeric slug would shadow the numeric-id fallback in
            // slug lookup and make another tournament unreachable by id.
            if (slug.All(char.IsAsciiDigit))
                slug = "tournament-" + slug;

            if ((createTournamentDTO.Rules?.Trim().Length ?? 0) > MaxRulesLength)
                return new TournamentResponseDTO { Message = "The rules are too long!" };

            if (!TryNormalizeDiscordInvite(createTournamentDTO.DiscordInviteUrl, out var discordInviteUrl))
                return new TournamentResponseDTO { Message = DiscordInviteMessage };

            // A missing date binds as default(DateTime) (year 1): with only
            // the close set, close > open passed and the tournament was
            // stored as open since year 1.
            if (createTournamentDTO.RegistrationOpenAt == default
                || createTournamentDTO.RegistrationCloseAt == default)
                return new TournamentResponseDTO { Message = "Set the registration open and close dates!" };

            if (createTournamentDTO.RegistrationCloseAt <= createTournamentDTO.RegistrationOpenAt)
                return new TournamentResponseDTO { Message = "Registration has to close after it opens!" };

            if (await _context.Tournaments.AnyAsync(t => t.Slug == slug))
                return new TournamentResponseDTO
                {
                    // Name the thing that actually collided: a custom slug
                    // can clash with a different tournament's name-derived
                    // slug, and "this name" sent the admin renaming in vain.
                    Message = slugSupplied
                        ? "A tournament with this slug already exists!"
                        : "A tournament with this name already exists!"
                };

            var tournament = new Tournament
            {
                Name = name,
                Slug = slug,
                HasLowerBracket = createTournamentDTO.HasLowerBracket,
                RegistrationOpenAt = createTournamentDTO.RegistrationOpenAt,
                RegistrationCloseAt = createTournamentDTO.RegistrationCloseAt,
                Status = TournamentStatus.Draft,
                Rules = CleanRules(createTournamentDTO.Rules),
                DiscordInviteUrl = discordInviteUrl,
                CreatedByUserId = userId,
                CreatedAt = DateTime.UtcNow
            };

            // The tournament and its first admin row are one change. Saved separately, a failure on
            // the second left a tournament nobody but a main admin could ever run.
            await using var transaction = await _context.Database.BeginTransactionAsync();

            _context.Tournaments.Add(tournament);
            await _context.SaveChangesAsync();

            // Whoever creates a tournament runs it: they become its first tournament admin.
            _context.TournamentAdmins.Add(new TournamentAdmin
            {
                TournamentId = tournament.Id,
                UserId = userId,
                AddedByUserId = userId,
                AddedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            // The creator's admin row landed with the tournament; drop
            // any cached refusal for the pair.
            TournamentAdminCache.Bump();

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament created successfully",
                Tournament = ToDTO(tournament, 0)
            };
        }

        // Editing can move the registration window (closing it early),
        // so it freezes registrations like SetStatus does.
        public async Task<TournamentResponseDTO> UpdateAsync(int id, UpdateTournamentDTO updateTournamentDTO)
        {
            await using var scope = await TournamentRegistrationLockScope
                .BeginAsync(_context, id, exclusive: true);
            if (!scope.Acquired)
                return new TournamentResponseDTO { Message = "The tournament is busy right now, please try again in a moment." };

            var result = await UpdateCoreAsync(id, updateTournamentDTO);
            await scope.CommitAsync();
            return result;
        }

        private async Task<TournamentResponseDTO> UpdateCoreAsync(int id, UpdateTournamentDTO updateTournamentDTO)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (tournament.Status == TournamentStatus.Finished)
                return new TournamentResponseDTO { Message = "This tournament is finished and can no longer be edited!" };

            if (updateTournamentDTO.RegistrationOpenAt == default
                || updateTournamentDTO.RegistrationCloseAt == default)
                return new TournamentResponseDTO { Message = "Set the registration open and close dates!" };

            if (updateTournamentDTO.RegistrationCloseAt <= updateTournamentDTO.RegistrationOpenAt)
                return new TournamentResponseDTO { Message = "Registration has to close after it opens!" };

            // Once the bracket is drawn its shape is fixed: toggling the lower bracket would not add
            // or remove the rounds that already exist, so the card would say double elimination while
            // the bracket is single, and moving the window could open registration into the draw.
            if (tournament.BracketGeneratedAt is not null)
            {
                if (updateTournamentDTO.HasLowerBracket != tournament.HasLowerBracket)
                    return new TournamentResponseDTO { Message = "The bracket is already drawn, so the format can no longer change!" };

                var now = DateTime.UtcNow;
                var wouldReopen = tournament.Status == TournamentStatus.Registration
                    && now >= updateTournamentDTO.RegistrationOpenAt
                    && now <= updateTournamentDTO.RegistrationCloseAt;

                if (wouldReopen)
                    return new TournamentResponseDTO { Message = "The bracket is already drawn, so registration cannot open again!" };
            }

            // The registration window itself freezes once the bracket is
            // drawn or the tournament is running: moving it then only
            // misleads players about a door that will not open. The name
            // (and, before registration closes, the rules) can still be edited.
            // Compared with a minute of slack: the edit form round-trips
            // through datetime-local, which drops seconds, so a tournament
            // created with seconds in its dates would otherwise look
            // "moved" on every edit that never touched them.
            static bool Moved(DateTime sent, DateTime stored) =>
                Math.Abs((sent - stored).TotalSeconds) >= 60;
            if ((tournament.BracketGeneratedAt is not null
                    || tournament.Status == TournamentStatus.Running)
                && (Moved(updateTournamentDTO.RegistrationOpenAt, tournament.RegistrationOpenAt)
                    || Moved(updateTournamentDTO.RegistrationCloseAt, tournament.RegistrationCloseAt)))
                return new TournamentResponseDTO { Message = "Registration dates are locked once the bracket is drawn or the tournament starts!" };

            if ((updateTournamentDTO.Rules?.Trim().Length ?? 0) > MaxRulesLength)
                return new TournamentResponseDTO { Message = "The rules are too long!" };

            // The rules lock when registration closes, on every path, this one
            // included: a rules change smuggled into a dates edit is still a
            // rules change. Unchanged rules never block the rest of the edit.
            if (updateTournamentDTO.Rules is not null
                && CleanRules(updateTournamentDTO.Rules) != tournament.Rules
                && !RulesEditable(tournament))
                return new TournamentResponseDTO { Message = RulesLockedMessage };

            // The Discord invite never locks: a dead link has to be fixable
            // mid-tournament. Null leaves it untouched, empty clears it.
            string? discordInviteUrl = tournament.DiscordInviteUrl;
            if (updateTournamentDTO.DiscordInviteUrl is not null
                && !TryNormalizeDiscordInvite(updateTournamentDTO.DiscordInviteUrl, out discordInviteUrl))
                return new TournamentResponseDTO { Message = DiscordInviteMessage };

            tournament.Name = updateTournamentDTO.Name.Trim();
            if (updateTournamentDTO.Rules is not null)
                tournament.Rules = CleanRules(updateTournamentDTO.Rules);
            tournament.DiscordInviteUrl = discordInviteUrl;
            tournament.HasLowerBracket = updateTournamentDTO.HasLowerBracket;
            // Locked window: keep the stored dates exactly. Writing the
            // sent values would let repeated sub-minute edits walk the
            // window forward 59 seconds at a time, and would silently
            // truncate stored seconds on an innocent rename.
            bool datesLocked = tournament.BracketGeneratedAt is not null
                || tournament.Status == TournamentStatus.Running;
            if (!datesLocked)
            {
                tournament.RegistrationOpenAt = updateTournamentDTO.RegistrationOpenAt;
                tournament.RegistrationCloseAt = updateTournamentDTO.RegistrationCloseAt;
            }

            await _context.SaveChangesAsync();

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id && (t.Status == TeamStatus.Registered || t.Status == TeamStatus.WithdrawalRequested));

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament updated successfully",
                Tournament = ToDTO(tournament, teamCount)
            };
        }

        public async Task<TournamentResponseDTO> SetStatusAsync(int id, UpdateTournamentStatusDTO updateTournamentStatusDTO)
        {
            // Closing (or reopening) registration and finishing are the
            // freeze side of the registration lock: in-flight joins land
            // first, none start until the status write commits.
            await using var scope = await TournamentRegistrationLockScope
                .BeginAsync(_context, id, exclusive: true);
            if (!scope.Acquired)
                return new TournamentResponseDTO { Message = "The tournament is busy right now, please try again in a moment." };

            var result = await SetStatusCoreAsync(id, updateTournamentStatusDTO);
            await scope.CommitAsync();
            return result;
        }

        private async Task<TournamentResponseDTO> SetStatusCoreAsync(int id, UpdateTournamentStatusDTO updateTournamentStatusDTO)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (!TryParseStatus(updateTournamentStatusDTO.Status, out var status))
                return new TournamentResponseDTO { Message = "Unknown tournament status!" };

            if (!IsAllowedStatusMove(tournament.Status, status))
                return new TournamentResponseDTO { Message = $"A tournament cannot move from {tournament.Status} to {status}!" };

            // The draw freezes the entry list. Reopening registration after it would let teams
            // in that have no place in the bracket and can never get one, so it is refused.
            if (status == TournamentStatus.Registration && tournament.BracketGeneratedAt is not null)
                return new TournamentResponseDTO { Message = "The bracket is already drawn, so registration cannot reopen!" };

            // Finishing by hand while matches are still open strands them:
            // results, veto and withdrawals all lock on Finished. The
            // automatic finish (last result entered) never hits this.
            if (status == TournamentStatus.Finished && tournament.Status != TournamentStatus.Finished)
            {
                // Running -> Finished with no matches at all is a status
                // accident, not a played tournament: no champion, no
                // history, and every lock keyed on Finished engages.
                var total = await _context.Matches.CountAsync(m => m.TournamentId == id);
                if (total == 0)
                    return new TournamentResponseDTO
                    {
                        Message = "This tournament has no matches yet, so it cannot be marked Finished!"
                    };

                var open = await _context.Matches.CountAsync(m =>
                    m.TournamentId == id &&
                    m.Status != MatchStatus.Done && m.Status != MatchStatus.Bye && m.Status != MatchStatus.Forfeit);
                if (open > 0)
                    return new TournamentResponseDTO
                    {
                        Message = $"This tournament still has {open} open match{(open == 1 ? "" : "es")}. Finish or forfeit them before marking it Finished!"
                    };
            }

            // Going back to Registration from Running is the undo for closing it too early, and
            // it stays available until the draw. Finished -> Running is the correction path.
            tournament.Status = status;
            await _context.SaveChangesAsync();

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id && (t.Status == TeamStatus.Registered || t.Status == TeamStatus.WithdrawalRequested));

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament status updated successfully",
                // So finishing a tournament returns its champion in the same
                // response instead of dropping it until the next fetch.
                Tournament = ToDTO(tournament, teamCount, await ChampionNameAsync(tournament))
            };
        }

        public async Task<TournamentResponseDTO> SetBannerAsync(int id, IFormFile? banner,
            CancellationToken cancellationToken = default)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (tournament.Status == TournamentStatus.Finished)
                return new TournamentResponseDTO { Message = "This tournament is finished, so its banner is locked!" };

            if (banner is null || banner.Length == 0)
                return new TournamentResponseDTO { Message = "Choose an image for the banner!" };

            if (banner.Length > MaxBannerSize)
                return new TournamentResponseDTO { Message = "A banner is at most 2 MB!" };

            var extension = Path.GetExtension(banner.FileName).ToLowerInvariant();

            if (!AllowedBannerExtensions.Contains(extension))
                return new TournamentResponseDTO { Message = "A banner has to be png, jpg or webp!" };

            SaveFileResultDTO uploaded;

            try
            {
                uploaded = await _files.UploadImageAsync(banner, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (ValorantTournament.Application.Exceptions.BadRequestException ex)
            {
                // A renamed non-image stops at the magic-bytes check with
                // a specific reason; do not flatten it into "try again".
                return new TournamentResponseDTO { Message = ex.Message };
            }
            catch (Exception ex)
            {
                // Cloudinary unreachable or misconfigured: the old banner simply stays.
                _logger.LogError(ex, "Banner upload failed for tournament {TournamentId}", id);
                return new TournamentResponseDTO { Message = "The banner could not be uploaded. Try again!" };
            }

            if (string.IsNullOrWhiteSpace(uploaded.URL))
                return new TournamentResponseDTO { Message = "The banner could not be uploaded. Try again!" };

            var oldPublicId = tournament.BannerPublicId;
            tournament.BannerUrl = uploaded.URL;
            tournament.BannerPublicId = uploaded.PublicId;
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                // The row never pointed at the new asset; do not leak it.
                await DeleteBannerQuietlyAsync(uploaded.PublicId);
                throw;
            }

            // The replacement is saved, so the old asset can go.
            if (oldPublicId is not null && oldPublicId != uploaded.PublicId)
                await DeleteBannerQuietlyAsync(oldPublicId);

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id && (t.Status == TeamStatus.Registered || t.Status == TeamStatus.WithdrawalRequested));

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament banner saved",
                Tournament = ToDTO(tournament, teamCount)
            };
        }

        public async Task<TournamentResponseDTO> UpdateRulesAsync(
            int id, UpdateTournamentRulesDTO dto, string userId, bool isMainAdmin)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            // The endpoint's filter already gates this; the service checks again so the
            // rule holds for any caller, the same way other services re-check scope.
            if (!isMainAdmin
                && !await _context.TournamentAdmins.AnyAsync(a => a.TournamentId == id && a.UserId == userId))
                return new TournamentResponseDTO { Message = "You do not run this tournament." };

            if (!RulesEditable(tournament))
                return new TournamentResponseDTO { Message = RulesLockedMessage };

            if ((dto.Rules?.Trim().Length ?? 0) > MaxRulesLength)
                return new TournamentResponseDTO { Message = "The rules are too long!" };

            tournament.Rules = CleanRules(dto.Rules);
            await _context.SaveChangesAsync();

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id && (t.Status == TeamStatus.Registered || t.Status == TeamStatus.WithdrawalRequested));

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament rules saved",
                Tournament = ToDTO(tournament, teamCount)
            };
        }

        public async Task<TournamentResponseDTO> UpdateDiscordInviteAsync(
            int id, UpdateTournamentDiscordDTO dto, string userId, bool isMainAdmin)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            // Same scope re-check as the rules endpoint. No status lock here:
            // the invite stays editable even once the tournament is running
            // or finished, because that is when a dead link hurts most.
            if (!isMainAdmin
                && !await _context.TournamentAdmins.AnyAsync(a => a.TournamentId == id && a.UserId == userId))
                return new TournamentResponseDTO { Message = "You do not run this tournament." };

            if (!TryNormalizeDiscordInvite(dto.DiscordInviteUrl, out var discordInviteUrl))
                return new TournamentResponseDTO { Message = DiscordInviteMessage };

            tournament.DiscordInviteUrl = discordInviteUrl;
            await _context.SaveChangesAsync();

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id && (t.Status == TeamStatus.Registered || t.Status == TeamStatus.WithdrawalRequested));

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Discord invite saved",
                // The invite stays editable on a finished tournament, so
                // this response has to carry the champion like the reads
                // do, or saving a link blanks it until the next fetch.
                Tournament = ToDTO(tournament, teamCount,
                    await ChampionNameAsync(tournament))
            };
        }

        public async Task<TournamentResponseDTO> DeleteAsync(int id)
        {
            // Locks first, reads after (fixed order: registration ->
            // bracket -> match-chat). The status check used to run
            // before the exclusive lock, so a tournament that turned
            // Running between the check and the delete was deleted
            // mid-play; and without the bracket lock a decisive
            // result could resolve against matches being deleted.
            await using var transaction = await _context.Database.BeginTransactionAsync();

            await using var registrationLock = await TournamentRegistrationLockScope
                .BeginAsync(_context, id, exclusive: true);
            if (!registrationLock.Acquired)
                return new TournamentResponseDTO { Message = "The tournament is busy right now, please try again in a moment." };

            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, id);
            if (!bracketLock.Acquired)
                return new TournamentResponseDTO { Message = "The tournament is busy right now, please try again in a moment." };

            _context.ChangeTracker.Clear();
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (tournament.Status == TournamentStatus.Running)
                return new TournamentResponseDTO { Message = "A running tournament cannot be deleted!" };

            // Ids only: loading ~1,022 match entities to delete them
            // through the change tracker was the slow path; the
            // teardown below is set-based, like a redraw.
            var matchIds = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == id)
                .Select(m => m.Id)
                .ToListAsync();

            // Chat locks before snapshotting screenshot ids, held to
            // commit (see MatchChatLockScope): deleting the matches
            // cascades rooms and messages away, and a send racing the
            // delete either lands first (its screenshot joins the delete
            // list) or waits and then refuses on the missing room.
            // One batched applock command for all rooms.
            await using var chatLocks = await MatchChatLockScope
                .BeginAsync(_context, matchIds, timeoutMs: 30000);
            if (!chatLocks.Acquired)
                return new TournamentResponseDTO { Message = "A match chat is busy right now, please try again in a moment." };

            // Ids only: a tournament can hold ~1,000 rooms of up to 30
            // screenshots, and nobody here reads the messages. Legacy
            // messages carry no public id; those assets leak (OPS.md).
            var screenshotIds = await _context.MatchMessages
                .AsNoTracking()
                .Where(m => m.MatchRoom.Match.TournamentId == id && m.ImagePublicId != null)
                .Select(m => m.ImagePublicId!)
                .ToListAsync();

            if (matchIds.Count > 0)
            {
                // Matches point at their rounds and at each other with
                // Restrict FKs, so the bracket comes apart first, the
                // same way a redraw does it: clear the self-links,
                // delete matches (dependents cascade), delete rounds.
                await _context.Matches
                    .Where(m => m.TournamentId == id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(m => m.NextMatchId, (int?)null)
                        .SetProperty(m => m.LoserNextMatchId, (int?)null));
                await _context.Matches
                    .Where(m => m.TournamentId == id)
                    .ExecuteDeleteAsync();
                await _context.Rounds
                    .Where(r => r.TournamentId == id)
                    .ExecuteDeleteAsync();
                // Set-based writes bypass SaveChanges; mark the public
                // cache dirty for the commit below.
                _context.MarkPublicDataDirty();
            }

            var bannerPublicId = tournament.BannerPublicId;
            _context.Tournaments.Remove(tournament);
            await _context.SaveChangesAsync();

            // The commit evicts the public cache (the saves above
            // touched matches/rounds/tournament); no explicit bump.
            await transaction.CommitAsync();
            // Its admin rows cascaded away with it; a cached true must
            // not keep answering for a tournament that no longer exists.
            TournamentAdminCache.Bump();

            // After the commit, so a rolled-back delete keeps its banner
            // and its chat screenshots.
            if (bannerPublicId is not null)
                screenshotIds.Add(bannerPublicId);
            await MatchChatAssets.DeleteQuietlyAsync(_files, _logger, screenshotIds);

            return new TournamentResponseDTO { IsSuccess = true, Message = "Tournament deleted successfully" };
        }

        public async Task<TournamentListResponseDTO> GetManagedAsync(string userId, bool isMainAdmin)
        {
            var query = _context.Tournaments.AsNoTracking().AsQueryable();

            if (!isMainAdmin)
            {
                query = query.Where(t =>
                    _context.TournamentAdmins.Any(a => a.TournamentId == t.Id && a.UserId == userId));
            }

            var rows = await query
                .OrderByDescending(t => t.RegistrationOpenAt)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count(team => team.Status == TeamStatus.Registered || team.Status == TeamStatus.WithdrawalRequested) })
                .ToListAsync();

            var champions = await ChampionNamesAsync(rows
                .Where(r => r.Tournament.Status == TournamentStatus.Finished)
                .Select(r => r.Tournament.Id)
                .ToList());

            return new TournamentListResponseDTO
            {
                IsSuccess = true,
                Tournaments = rows
                    .Select(r => ToDTO(r.Tournament, r.TeamCount,
                        champions.GetValueOrDefault(r.Tournament.Id)))
                    .ToList()
            };
        }

        // The champion is the winner of the terminal match: the one nobody
        // advances from, winner or loser - the single-elimination final, or
        // the grand final in double elimination. One query for every finished
        // tournament in the list, never one per row. A finished tournament
        // whose final has no winner (both teams withdrew) has no champion.
        private async Task<Dictionary<int, string>> ChampionNamesAsync(
            IReadOnlyCollection<int> finishedTournamentIds)
        {
            if (finishedTournamentIds.Count == 0)
                return new Dictionary<int, string>();

            var rows = await _context.Matches
                .AsNoTracking()
                .Where(m => finishedTournamentIds.Contains(m.TournamentId)
                    && m.NextMatchId == null
                    && m.LoserNextMatchId == null
                    && m.WinnerTeamId != null)
                .Select(m => new { m.TournamentId, WinnerName = m.Winner!.Name })
                .ToListAsync();

            return rows
                .GroupBy(r => r.TournamentId)
                .ToDictionary(g => g.Key, g => g.First().WinnerName);
        }

        private async Task<string?> ChampionNameAsync(Tournament tournament)
        {
            if (tournament.Status != TournamentStatus.Finished)
                return null;

            var champions = await ChampionNamesAsync(new[] { tournament.Id });
            return champions.GetValueOrDefault(tournament.Id);
        }

        private const string RulesLockedMessage =
            "The rules are locked once registration closes, so players keep the rules they signed up under.";

        // Editable while the tournament is still a draft, or while registration
        // is open in time: once the close time passes or the bracket is drawn,
        // the rules players signed up under are fixed, for main admins too.
        private static bool RulesEditable(Tournament tournament) =>
            tournament.Status == TournamentStatus.Draft
            || (tournament.Status == TournamentStatus.Registration
                && tournament.BracketGeneratedAt is null
                && DateTime.UtcNow < tournament.RegistrationCloseAt);

        private const string DiscordInviteMessage =
            "That Discord invite does not look right. Paste a discord.gg or discord.com/invite link!";

        // Only a real Discord invite is stored, in canonical
        // https://discord.gg/<code> form. Pasting without a scheme, with
        // http, or as discord.com/invite/<code> all land in the same shape;
        // anything else (another host, a channel link, a query string) is
        // refused instead of being shown to every visitor as a join button.
        // Empty means no invite.
        private static bool TryNormalizeDiscordInvite(string? value, out string? normalized)
        {
            normalized = null;
            var clean = value?.Trim();
            if (string.IsNullOrEmpty(clean))
                return true;

            if (!clean.Contains("://", StringComparison.Ordinal))
                clean = "https://" + clean;

            if (!Uri.TryCreate(clean, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !uri.IsDefaultPort
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment))
                return false;

            var host = uri.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal))
                host = host[4..];

            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string? code = (host, segments.Length) switch
            {
                ("discord.gg", 1) => segments[0],
                ("discord.com", 2) when segments[0] == "invite" => segments[1],
                ("discordapp.com", 2) when segments[0] == "invite" => segments[1],
                _ => null,
            };

            if (code is null || !Regex.IsMatch(code, "^[A-Za-z0-9-]{2,64}$"))
                return false;

            normalized = "https://discord.gg/" + code;
            return true;
        }

        // Trimmed, and empty means no rules at all rather than a blank panel.
        private static string? CleanRules(string? rules)
        {
            var clean = rules?.Trim();
            if (string.IsNullOrEmpty(clean)) return null;
            return clean;
        }

        private static bool IsRegistrationOpen(Tournament tournament)
        {
            var now = DateTime.UtcNow;
            return tournament.Status == TournamentStatus.Registration
                && tournament.BracketGeneratedAt is null
                && now >= tournament.RegistrationOpenAt
                && now <= tournament.RegistrationCloseAt;
        }

        // Exact enum name only: Enum.TryParse also accepts numbers and
        // comma combinations ("Registration, Running" parses as Finished).
        private static bool TryParseStatus(string? value, out TournamentStatus status)
        {
            status = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var name = Enum.GetNames<TournamentStatus>()
                .FirstOrDefault(n => string.Equals(n, value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name is null) return false;
            status = Enum.Parse<TournamentStatus>(name);
            return true;
        }

        private static string BuildSlug(string value)
        {
            var lowered = value.Trim().ToLowerInvariant();
            var dashed = Regex.Replace(lowered, "[^a-z0-9]+", "-");
            return dashed.Trim('-');
        }

        private async Task DeleteBannerQuietlyAsync(string? publicId)
        {
            if (string.IsNullOrWhiteSpace(publicId)) return;
            try { await _files.DeleteFileAsync(publicId, "image"); }
            catch (Exception ex)
            {
                // Best effort: the tournament state is already correct; a
                // leaked asset is a cleanup job, not a failed request.
                _logger.LogWarning(ex, "Could not delete banner asset {PublicId}", publicId);
            }
        }

        private static TournamentDTO ToDTO(
            Tournament tournament, int teamCount, string? championName = null) => new TournamentDTO
        {
            Id = tournament.Id,
            Name = tournament.Name,
            Slug = tournament.Slug,
            HasLowerBracket = tournament.HasLowerBracket,
            RegistrationOpenAt = tournament.RegistrationOpenAt,
            RegistrationCloseAt = tournament.RegistrationCloseAt,
            Status = tournament.Status.ToString(),
            BracketGeneratedAt = tournament.BracketGeneratedAt,
            BannerUrl = tournament.BannerUrl,
            Rules = tournament.Rules,
            DiscordInviteUrl = tournament.DiscordInviteUrl,
            TeamCount = teamCount,
            RegistrationOpen = IsRegistrationOpen(tournament),
            ChampionName = championName,
            CreatedAt = tournament.CreatedAt
        };

        // The only moves an admin can make. Anything else - reopening a finished tournament to
        // registration, jumping Draft straight to Running, skipping the draw - is refused here.
        private static bool IsAllowedStatusMove(TournamentStatus from, TournamentStatus to)
        {
            return (from, to) switch
            {
                (TournamentStatus.Draft, TournamentStatus.Registration) => true,
                (TournamentStatus.Registration, TournamentStatus.Running) => true,
                (TournamentStatus.Running, TournamentStatus.Registration) => true,
                (TournamentStatus.Running, TournamentStatus.Finished) => true,
                (TournamentStatus.Finished, TournamentStatus.Running) => true,
                _ => false
            };
        }
    }
}