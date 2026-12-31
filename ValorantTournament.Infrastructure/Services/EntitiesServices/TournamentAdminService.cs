using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValorantTournament.Application.DTOs.PlayerDTOs;
using ValorantTournament.Application.DTOs.TournamentDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    // Every tournament-scoped endpoint asks this class, so the rule is written once.
    public class TournamentAdminService : ITournamentAdminService
    {
        private readonly AppDbContext _context;
        private readonly UserManager<AppUser> _userManager;
        private readonly IMemoryCache? _cache;
        private readonly IMatchChatConnectionRevoker? _chatRevoker;

        // Scoped per request: the authorization filter and the controller
        // both ask these questions in one request (Veto Reset and Team
        // Rename asked twice), so answers are cached for the request
        // instead of re-querying. Both facts also ride
        // TournamentAdminCache across requests for 60 seconds: the
        // tournament-admin fact is invalidated on every add/remove, so a
        // revoked admin is still refused on their next call, and the
        // main-admin fact — which no endpoint grants or revokes on an
        // existing account — is bounded by the TTL. Without that, every
        // ordinary player's CanManage check paid a SQL round trip on
        // every request even with the scoped refusal already cached.
        private readonly Dictionary<string, bool> _mainAdminCache = new();
        private readonly Dictionary<(int, string), bool> _tournamentAdminCache = new();
        private readonly Dictionary<(TournamentScope, int), int?> _resolveCache = new();

        public TournamentAdminService(AppDbContext context, UserManager<AppUser> userManager,
            IMemoryCache? cache = null,
            IMatchChatConnectionRevoker? chatRevoker = null)
        {
            _context = context;
            _userManager = userManager;
            _cache = cache;
            _chatRevoker = chatRevoker;
        }

        public async Task<bool> IsMainAdminAsync(string? userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return false;

            if (_mainAdminCache.TryGetValue(userId, out var cached))
                return cached;

            // Version first, query second, as in IsTournamentAdminAsync.
            var version = TournamentAdminCache.Version;
            if (TournamentAdminCache.TryGetMainAdmin(_cache, version, userId, out var shared))
            {
                _mainAdminCache[userId] = shared;
                return shared;
            }

            // One join instead of FindById + IsInRole: this runs on every
            // CanManage check, including ordinary players opening a bracket.
            var result = await _context.UserRoles
                .Join(_context.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
                .AnyAsync(x => x.UserId == userId && x.Name == "Admin");
            TournamentAdminCache.SetMainAdmin(_cache, version, userId, result);
            _mainAdminCache[userId] = result;
            return result;
        }

        public async Task<bool> IsTournamentAdminAsync(int tournamentId, string? userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return false;

            if (_tournamentAdminCache.TryGetValue((tournamentId, userId), out var cached))
                return cached;

            // Version first, query second: an add/remove committing
            // between the two bumps the version, and this answer is then
            // stored under the orphaned old version (see the cache).
            var version = TournamentAdminCache.Version;
            if (TournamentAdminCache.TryGet(_cache, version, tournamentId, userId, out var shared))
            {
                _tournamentAdminCache[(tournamentId, userId)] = shared;
                return shared;
            }

            var result = await _context.TournamentAdmins
                .AsNoTracking()
                .AnyAsync(a => a.TournamentId == tournamentId && a.UserId == userId);
            TournamentAdminCache.Set(_cache, version, tournamentId, userId, result);
            _tournamentAdminCache[(tournamentId, userId)] = result;
            return result;
        }

        public async Task<bool> CanManageAsync(int tournamentId, string? userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return false;

            // A cached true settles it on its own: requiring both facts
            // before answering meant a caller who had just proved one
            // (the filter's tournament-admin check, a main-admin check)
            // still paid the combined query below.
            if ((_mainAdminCache.TryGetValue(userId, out var main) && main)
                || (_tournamentAdminCache.TryGetValue((tournamentId, userId), out var scoped) && scoped))
                return true;
            if (_mainAdminCache.ContainsKey(userId)
                && _tournamentAdminCache.ContainsKey((tournamentId, userId)))
                return false;

            var version = TournamentAdminCache.Version;
            if (TournamentAdminCache.TryGet(_cache, version, tournamentId, userId, out var shared))
            {
                _tournamentAdminCache[(tournamentId, userId)] = shared;
                if (shared)
                    return true;
                // Scoped is settled false; only the main-admin fact is
                // left, and it rides the same cross-request cache.
                return await IsMainAdminAsync(userId);
            }
            if (TournamentAdminCache.TryGetMainAdmin(_cache, version, userId, out var sharedMain))
            {
                _mainAdminCache[userId] = sharedMain;
                if (sharedMain)
                    return true;
                // Main is settled false; only the scoped fact is left.
                return await IsTournamentAdminAsync(tournamentId, userId);
            }

            // One query for both facts instead of two sequential round
            // trips on every tournament-scoped request.
            var facts = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new
                {
                    IsMain = _context.UserRoles
                        .Join(_context.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
                        .Any(x => x.UserId == userId && x.Name == "Admin"),
                    IsScoped = _context.TournamentAdmins
                        .Any(a => a.TournamentId == tournamentId && a.UserId == userId),
                })
                .FirstOrDefaultAsync();

            _mainAdminCache[userId] = facts?.IsMain ?? false;
            _tournamentAdminCache[(tournamentId, userId)] = facts?.IsScoped ?? false;
            TournamentAdminCache.Set(
                _cache, version, tournamentId, userId, facts?.IsScoped ?? false);
            TournamentAdminCache.SetMainAdmin(
                _cache, version, userId, facts?.IsMain ?? false);
            return (facts?.IsMain ?? false) || (facts?.IsScoped ?? false);
        }

        public async Task<bool> CanManageFreshAsync(int tournamentId, string? userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return false;

            var facts = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new
                {
                    IsMain = _context.UserRoles
                        .Join(_context.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
                        .Any(x => x.UserId == userId && x.Name == "Admin"),
                    IsScoped = _context.TournamentAdmins
                        .Any(a => a.TournamentId == tournamentId && a.UserId == userId),
                })
                .FirstOrDefaultAsync();
            return (facts?.IsMain ?? false) || (facts?.IsScoped ?? false);
        }

        public async Task<bool> CanManageMatchAsync(int matchId, string? userId)
        {
            var tournamentId = await ResolveTournamentIdAsync(TournamentScope.Match, matchId);

            return tournamentId is not null && await CanManageAsync(tournamentId.Value, userId);
        }

        public async Task<bool> CanManageTeamAsync(int teamId, string? userId)
        {
            var tournamentId = await ResolveTournamentIdAsync(TournamentScope.Team, teamId);

            return tournamentId is not null && await CanManageAsync(tournamentId.Value, userId);
        }

        public async Task<int?> ResolveTournamentIdAsync(TournamentScope scope, int id)
        {
            if (_resolveCache.TryGetValue((scope, id), out var cached))
                return cached;

            int? result = scope switch
            {
                TournamentScope.Tournament => id,
                TournamentScope.Match => await _context.Matches
                    .AsNoTracking()
                    .Where(m => m.Id == id)
                    .Select(m => (int?)m.TournamentId)
                    .FirstOrDefaultAsync(),
                TournamentScope.Round => await _context.Rounds
                    .AsNoTracking()
                    .Where(r => r.Id == id)
                    .Select(r => (int?)r.TournamentId)
                    .FirstOrDefaultAsync(),
                TournamentScope.Team => await _context.Teams
                    .AsNoTracking()
                    .Where(t => t.Id == id)
                    .Select(t => (int?)t.TournamentId)
                    .FirstOrDefaultAsync(),
                _ => null,
            };

            _resolveCache[(scope, id)] = result;
            return result;
        }

        public async Task<PlayerDirectoryResponseDTO> ListPlayersAsync(
            string userId, bool isMainAdmin,
            string? search = null, int? tournamentId = null,
            int page = 1, int pageSize = 50)
        {
            // The scope is decided here, never by the caller: a main admin sees
            // every account, a tournament admin only the players of the
            // tournaments they run, and anyone else gets nothing. Emails are
            // included so a tournament admin can reach their own registrants
            // directly instead of going through a main admin.
            List<int>? managedIds = null;
            if (!isMainAdmin)
            {
                managedIds = await _context.TournamentAdmins
                    .AsNoTracking()
                    .Where(a => a.UserId == userId)
                    .Select(a => a.TournamentId)
                    .ToListAsync();

                if (managedIds.Count == 0)
                    return new PlayerDirectoryResponseDTO
                    {
                        Message = "You do not run a tournament, so there are no players to show."
                    };

                // Filtering by a tournament they do not run intersected
                // with their own players, which still revealed which
                // of their players also play over there. Refuse it
                // outright instead of answering a narrower question.
                if (tournamentId is not null && !managedIds.Contains(tournamentId.Value))
                    return new PlayerDirectoryResponseDTO
                    {
                        Message = "You do not run that tournament, so its players are not yours to see."
                    };
            }

            // Upper bound too: (page - 1) * pageSize below overflowed
            // int for a page near int.MaxValue and Skip went negative
            // (EF/SQL then error or, worse, wrap to the first page).
            // 100,000 pages at 100 a page is ten million players —
            // past any directory this site will hold, so a clamped
            // page simply answers empty.
            page = Math.Clamp(page, 1, 100_000);
            pageSize = Math.Clamp(pageSize, 1, 100);

            // Scoped, searched and paged in SQL. The old shape loaded every
            // seat and up to 2,000 users, then filtered in the browser: at
            // 300 teams with substitutes the cap silently dropped players
            // from admin search and the member-id list ran to thousands of
            // parameters. EXISTS keeps the scope in the query itself.
            var usersQuery = _context.Users.AsNoTracking().AsQueryable();
            if (managedIds is not null)
            {
                var scope = managedIds;
                usersQuery = usersQuery.Where(u => _context.TeamMembers
                    .Any(m => m.UserId == u.Id && scope.Contains(m.TournamentId)));
            }
            if (tournamentId is not null)
            {
                var filterId = tournamentId.Value;
                usersQuery = usersQuery.Where(u => _context.TeamMembers
                    .Any(m => m.UserId == u.Id && m.TournamentId == filterId));
            }
            var needle = search?.Trim();
            if (!string.IsNullOrEmpty(needle))
            {
                usersQuery = usersQuery.Where(u =>
                    (u.UserName != null && u.UserName.Contains(needle)) ||
                    (u.Email != null && u.Email.Contains(needle)) ||
                    u.RiotId.Contains(needle) ||
                    u.DiscordId.Contains(needle));
            }

            var totalCount = await usersQuery.CountAsync();
            var users = await usersQuery
                .OrderBy(u => u.NormalizedUserName)
                .ThenBy(u => u.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(u => new
                {
                    u.Id,
                    u.UserName,
                    u.Email,
                    u.RiotId,
                    u.DiscordId,
                    IsMainAdmin = _context.UserRoles
                        .Join(_context.Roles, ur => ur.RoleId, r => r.Id,
                            (ur, r) => new { ur.UserId, r.Name })
                        .Any(x => x.UserId == u.Id && x.Name == "Admin"),
                })
                .ToListAsync();

            // Seats only for the page being shown (at most 100 ids), still
            // scoped to the caller's tournaments.
            var pageIds = users.Select(u => u.Id).ToList();
            var membershipQuery = _context.TeamMembers.AsNoTracking()
                .Where(m => pageIds.Contains(m.UserId));
            if (managedIds is not null)
            {
                var scope = managedIds;
                membershipQuery = membershipQuery.Where(m => scope.Contains(m.TournamentId));
            }
            var seats = await membershipQuery
                .Join(_context.Teams.AsNoTracking(),
                    m => m.TeamId, t => t.Id,
                    (m, t) => new { m.UserId, m.TournamentId, m.TeamId, TeamName = t.Name, t.CaptainUserId, TeamStatus = t.Status })
                .Join(_context.Tournaments.AsNoTracking(),
                    x => x.TournamentId, t => t.Id,
                    (x, t) => new
                    {
                        x.UserId,
                        x.TournamentId,
                        TournamentName = t.Name,
                        x.TeamId,
                        x.TeamName,
                        x.CaptainUserId,
                        x.TeamStatus,
                    })
                .OrderBy(x => x.TournamentName)
                .ThenBy(x => x.TeamName)
                .ToListAsync();

            // Filter-dropdown options: scoped tournaments that have players.
            var tournamentsQuery = _context.Tournaments.AsNoTracking()
                .Where(t => _context.TeamMembers.Any(m => m.TournamentId == t.Id));
            if (managedIds is not null)
            {
                var scope = managedIds;
                tournamentsQuery = tournamentsQuery.Where(t => scope.Contains(t.Id));
            }
            var tournaments = await tournamentsQuery
                .OrderBy(t => t.Name)
                .Select(t => new PlayerDirectoryTournamentDTO { Id = t.Id, Name = t.Name })
                .ToListAsync();

            var seatsByUser = seats
                .GroupBy(x => x.UserId)
                .ToDictionary(g => g.Key, g => g.ToList());

            return new PlayerDirectoryResponseDTO
            {
                IsSuccess = true,
                IsMainAdmin = isMainAdmin,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                Tournaments = tournaments,
                Players = users.Select(u => new PlayerDirectoryEntryDTO
                {
                    UserId = u.Id,
                    UserName = u.UserName ?? "Unknown",
                    Email = u.Email ?? string.Empty,
                    RiotId = u.RiotId,
                    DiscordId = u.DiscordId,
                    IsMainAdmin = u.IsMainAdmin,
                    Memberships = seatsByUser.TryGetValue(u.Id, out var mine)
                        ? mine.Select(x => new PlayerMembershipDTO
                        {
                            TournamentId = x.TournamentId,
                            TournamentName = x.TournamentName,
                            TeamId = x.TeamId,
                            TeamName = x.TeamName,
                            // Derived from the team's captain, so a transfer
                            // shows correctly even if the stored role lags.
                            Role = x.CaptainUserId == u.Id ? "Captain" : "Player",
                            TeamStatus = x.TeamStatus.ToString(),
                        }).ToList()
                        : new List<PlayerMembershipDTO>(),
                }).ToList(),
            };
        }

        public async Task<TournamentAdminListResponseDTO> ListAsync(int tournamentId)
        {
            if (!await _context.Tournaments.AnyAsync(t => t.Id == tournamentId))
                return new TournamentAdminListResponseDTO { Message = "Tournament not found!" };

            var rows = await _context.TournamentAdmins
                .AsNoTracking()
                .Where(a => a.TournamentId == tournamentId)
                .OrderBy(a => a.AddedAt)
                .ToListAsync();

            var userIds = rows.Select(a => a.UserId)
                .Concat(rows.Select(a => a.AddedByUserId))
                .Distinct()
                .ToList();

            var users = await _context.Users
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.UserName, u.Email })
                .ToListAsync();

            string NameOf(string id) => users.FirstOrDefault(u => u.Id == id)?.UserName ?? "Unknown";
            string EmailOf(string id) => users.FirstOrDefault(u => u.Id == id)?.Email ?? string.Empty;

            return new TournamentAdminListResponseDTO
            {
                IsSuccess = true,
                Admins = rows.Select(a => new TournamentAdminDTO
                {
                    UserId = a.UserId,
                    UserName = NameOf(a.UserId),
                    Email = EmailOf(a.UserId),
                    AddedByUserId = a.AddedByUserId,
                    AddedByName = NameOf(a.AddedByUserId),
                    AddedAt = a.AddedAt
                }).ToList()
            };
        }

        public async Task<TournamentAdminResponseDTO> AddAsync(int tournamentId, string email, string addedByUserId)
        {
            // Exclusive registration lock: adding an admin must not race
            // the same player's join/create (shared), or both checks pass
            // and a player-admin is born. Player operations no longer
            // touch the tournament row, so the lock is the serialiser.
            await using var scope = await TournamentRegistrationLockScope
                .BeginAsync(_context, tournamentId, exclusive: true);
            if (!scope.Acquired)
                return new TournamentAdminResponseDTO { Message = "The tournament is busy right now, please try again in a moment." };

            var result = await AddCoreAsync(tournamentId, email, addedByUserId);
            await scope.CommitAsync();
            if (result.IsSuccess && result.Admin is not null)
            {
                // After the commit, so a check starting now reloads the
                // row that just landed instead of a cached refusal.
                TournamentAdminCache.Bump();
                _tournamentAdminCache[(tournamentId, result.Admin.UserId)] = true;
            }
            return result;
        }

        private async Task<TournamentAdminResponseDTO> AddCoreAsync(int tournamentId, string email, string addedByUserId)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);
            if (tournament is null)
                return new TournamentAdminResponseDTO { Message = "Tournament not found!" };

            var cleanEmail = (email ?? string.Empty).Trim();

            if (cleanEmail.Length == 0)
                return new TournamentAdminResponseDTO { Message = "Enter the email address of the account." };

            // No account, no role: adding an admin never creates a user.
            var user = await _userManager.FindByEmailAsync(cleanEmail);

            if (user is null)
                return new TournamentAdminResponseDTO
                {
                    Message = "No account uses " + cleanEmail + ". They have to register on the site first, then you can add them to this tournament."
                };

            // Direct read, not the cache: a cached false from before a
            // concurrent add committed would insert a duplicate row.
            if (await _context.TournamentAdmins.AsNoTracking()
                    .AnyAsync(a => a.TournamentId == tournamentId && a.UserId == user.Id))
                return new TournamentAdminResponseDTO { Message = "This user already runs this tournament." };

            // A player of the tournament cannot also run it: they would be entering
            // their own results. Playing in another tournament is fine.
            var isPlayer = await _context.TeamMembers
                .AsNoTracking()
                .AnyAsync(m => m.TournamentId == tournamentId && m.UserId == user.Id);

            if (isPlayer)
                return new TournamentAdminResponseDTO { Message = "This user plays in this tournament, so they cannot be its admin." };

            var row = new TournamentAdmin
            {
                TournamentId = tournamentId,
                UserId = user.Id,
                AddedByUserId = addedByUserId,
                AddedAt = DateTime.UtcNow
            };

            _context.TournamentAdmins.Add(row);

            // Running the tournament and holding a player's seat in it are
            // exclusive; their pending invites here are cancelled with it.
            var invites = await _context.TeamInvites
                .Where(i => i.InvitedUserId != null && i.InvitedUserId == user.Id
                    && i.Status == InviteStatus.Pending
                    && i.Team.TournamentId == tournamentId)
                .ToListAsync();
            foreach (var invite in invites)
            {
                invite.Status = InviteStatus.Cancelled;
                invite.RespondedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync();

            // The list endpoint fills AddedByName; the add response left it
            // empty, so the row the UI just inserted showed no adder until
            // the next refetch.
            var addedBy = await _userManager.FindByIdAsync(addedByUserId);

            return new TournamentAdminResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament admin added.",
                Admin = new TournamentAdminDTO
                {
                    UserId = user.Id,
                    UserName = user.UserName ?? "Unknown",
                    Email = user.Email ?? string.Empty,
                    AddedByUserId = addedByUserId,
                    AddedByName = addedBy?.UserName ?? "Unknown",
                    AddedAt = row.AddedAt
                }
            };
        }

        public async Task<TournamentAdminResponseDTO> RemoveAsync(int tournamentId, string userId)
        {
            var row = await _context.TournamentAdmins
                .FirstOrDefaultAsync(a => a.TournamentId == tournamentId && a.UserId == userId);

            if (row is null)
                return new TournamentAdminResponseDTO { Message = "This user does not run this tournament." };

            // No cascade and nothing else changes: the tournament, its teams, its
            // bracket and its matches stay exactly as they are.
            _context.TournamentAdmins.Remove(row);
            await _context.SaveChangesAsync();

            // After the save, so the removed admin's next check reloads
            // instead of riding a cached true.
            TournamentAdminCache.Bump();
            _tournamentAdminCache[(tournamentId, userId)] = false;

            // Out of this tournament's match rooms now, not at the
            // next hub sweep. A main admin keeps every room through
            // the role, so removing their scoped row evicts nothing.
            // Best-effort; the sweep backstops a failed eviction.
            if (_chatRevoker is not null && !await IsMainAdminAsync(userId))
            {
                var matchIds = await _context.Matches.AsNoTracking()
                    .Where(m => m.TournamentId == tournamentId)
                    .Select(m => m.Id)
                    .ToListAsync();
                await _chatRevoker.RevokeUserFromMatchesAsync(userId, matchIds);
            }

            return new TournamentAdminResponseDTO { IsSuccess = true, Message = "Tournament admin removed." };
        }
    }
}