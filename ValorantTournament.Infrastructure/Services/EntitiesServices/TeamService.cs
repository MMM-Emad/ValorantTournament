using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Infrastructure.Services;
using ValorantTournament.Application.DTOs.TeamDTOs;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Infrastructure.Services.AuthenticationServices;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class TeamService : ITeamService
    {
        // 5v5: five players is the minimum, and the team counts as registered the moment
        // it reaches five. Two more can be added as subs, so the roster caps at seven.
        private const int MinTeamSize = 5;
        private const int MaxTeamSize = 7;
        private const int InviteLifetimeDays = 7;

        // No O/0 and no I/1: a code is read out loud and typed by hand.
        private const string JoinCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private const int JoinCodeLength = 8;

        private readonly AppDbContext _context;
        private readonly ITournamentAdminService _tournamentAdmins;
        private readonly IMatchChatConnectionRevoker? _chatRevoker;

        public TeamService(AppDbContext context, ITournamentAdminService tournamentAdmins,
            IMatchChatConnectionRevoker? chatRevoker = null)
        {
            _context = context;
            _tournamentAdmins = tournamentAdmins;
            _chatRevoker = chatRevoker;
        }

        public async Task<TeamListResponseDTO> GetByTournamentAsync(int tournamentId, string? viewerUserId = null)
        {
            // Only the anonymous payload is cached and shared: a signed-in
            // viewer can see their own join code (captain) and contact ids
            // (their team, or every team for a tournament admin), which
            // must never ride the shared copy. Signed-in reads used to
            // bypass the cache and re-run the whole list query — at 300
            // teams that is the expensive read, paid by every player
            // refreshing the tournament page. Now they copy the cached
            // anonymous payload and patch in only their own fields,
            // loaded fresh, so the privacy shape is exactly what the
            // uncached read produced.
            var anonymous = await PublicReadCache.GetOrCreateAsync(
                $"teams:{tournamentId}",
                () => GetByTournamentCoreAsync(tournamentId),
                result => result.IsSuccess);
            if (viewerUserId is null || !anonymous.IsSuccess)
                return anonymous;

            var viewerRunsTournament = await _tournamentAdmins
                .CanManageAsync(tournamentId, viewerUserId);
            var myTeamIds = await _context.TeamMembers
                .AsNoTracking()
                .Where(m => m.TournamentId == tournamentId && m.UserId == viewerUserId)
                .Select(m => m.TeamId)
                .ToListAsync();

            // The join code only ever reaches the captain, and both the
            // captaincy and the code are read fresh rather than from the
            // cached copy (which never holds a code): a regenerated code
            // shows immediately, and a captain who just handed the team
            // over does not keep reading it off a stale cached DTO.
            var captainTeam = anonymous.Teams
                .FirstOrDefault(t => t.CaptainUserId == viewerUserId);
            var joinCode = captainTeam is null
                ? null
                : await _context.Teams
                    .AsNoTracking()
                    .Where(t => t.Id == captainTeam.Id
                        && t.CaptainUserId == viewerUserId)
                    .Select(t => t.JoinCode)
                    .FirstOrDefaultAsync();

            // Contact ids: every player for a tournament admin, only the
            // viewer's own team for a member, nobody else. Loaded by
            // joining the tournament's seats, not by sending every
            // member id back as an IN list (2,100 ids at 300 teams is
            // the SQL Server parameter ceiling).
            var contactTeamIds = viewerRunsTournament
                ? anonymous.Teams.Select(t => t.Id).ToHashSet()
                : myTeamIds.ToHashSet();
            var contacts = contactTeamIds.Count == 0
                ? new Dictionary<string, (string RiotId, string DiscordId)>()
                : (await _context.TeamMembers
                    .AsNoTracking()
                    .Where(m => m.TournamentId == tournamentId
                        && (viewerRunsTournament || myTeamIds.Contains(m.TeamId)))
                    .Join(_context.Users.AsNoTracking(),
                        m => m.UserId, u => u.Id,
                        (m, u) => new { u.Id, u.RiotId, u.DiscordId })
                    .Distinct()
                    .ToListAsync())
                    .ToDictionary(u => u.Id, u => (u.RiotId, u.DiscordId));

            // Copy, never mutate: the anonymous DTO is the shared cached
            // object, and stamping a join code or contact ids onto it
            // would hand them to every later visitor.
            return new TeamListResponseDTO
            {
                IsSuccess = anonymous.IsSuccess,
                Message = anonymous.Message,
                Teams = anonymous.Teams.Select(team => new TeamDTO
                {
                    Id = team.Id,
                    TournamentId = team.TournamentId,
                    TournamentName = team.TournamentName,
                    TournamentSlug = team.TournamentSlug,
                    TournamentStatus = team.TournamentStatus,
                    RegistrationOpen = team.RegistrationOpen,
                    Name = team.Name,
                    CaptainUserId = team.CaptainUserId,
                    JoinCode = captainTeam is not null && team.Id == captainTeam.Id
                        ? joinCode
                        : null,
                    Status = team.Status,
                    MemberCount = team.MemberCount,
                    MinMembers = team.MinMembers,
                    MaxMembers = team.MaxMembers,
                    PendingInvites = team.PendingInvites,
                    InviteSlotsLeft = team.InviteSlotsLeft,
                    CreatedAt = team.CreatedAt,
                    Members = team.Members.Select(member =>
                    {
                        contacts.TryGetValue(member.UserId, out var contact);
                        var show = contactTeamIds.Contains(team.Id)
                            && contact.RiotId is not null;
                        return new TeamMemberDTO
                        {
                            UserId = member.UserId,
                            UserName = member.UserName,
                            RiotId = show ? contact.RiotId! : string.Empty,
                            DiscordId = show ? contact.DiscordId ?? string.Empty : string.Empty,
                            Role = member.Role,
                            JoinedAt = member.JoinedAt,
                        };
                    }).ToList(),
                }).ToList(),
            };
        }

        private async Task<TeamListResponseDTO> GetByTournamentCoreAsync(int tournamentId)
        {
            // Name/slug/status/dates once, not the whole tournament row
            // (Rules text included) joined onto every team.
            var tournament = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Id == tournamentId)
                .Select(t => new Tournament
                {
                    Id = t.Id,
                    Name = t.Name,
                    Slug = t.Slug,
                    Status = t.Status,
                    RegistrationOpenAt = t.RegistrationOpenAt,
                    RegistrationCloseAt = t.RegistrationCloseAt,
                    BracketGeneratedAt = t.BracketGeneratedAt
                })
                .FirstOrDefaultAsync();

            if (tournament is null)
                return new TeamListResponseDTO { Message = "Tournament not found!" };

            var teams = await _context.Teams
                .AsNoTracking()
                .Include(t => t.Members)
                .Where(t => t.TournamentId == tournamentId)
                .OrderBy(t => t.Name)
                .ToListAsync();
            foreach (var team in teams)
                team.Tournament = tournament;

            // Pending-invite counts by GroupBy instead of loading every
            // historical invite row just to count the live ones.
            var now = DateTime.UtcNow;
            var pendingCounts = await _context.TeamInvites
                .AsNoTracking()
                .Where(i => i.Team!.TournamentId == tournamentId
                    && i.Status == InviteStatus.Pending && i.ExpiresAt > now)
                .GroupBy(i => i.TeamId)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.TeamId, g => g.Count);

            var users = await LoadTournamentUsersAsync(tournamentId);

            return new TeamListResponseDTO
            {
                IsSuccess = true,
                // Anonymous shape: no viewer, so no join code and no
                // contact ids anywhere in the shared cached payload.
                Teams = teams.Select(t => ToDTO(t, users,
                    pendingInvites: pendingCounts.GetValueOrDefault(t.Id))).ToList()
            };
        }

        public async Task<TeamListResponseDTO> GetMineAsync(string userId)
        {
            var teams = await _context.Teams
                .AsNoTracking()
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .AsSplitQuery()
                .Where(t => t.Members.Any(m => m.UserId == userId))
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync();

            // A team created before join codes existed gets one here, the first time
            // one of its members opens this page, so no backfill migration is needed.
            await EnsureJoinCodesAsync(teams);

            var teamIds = teams.Select(t => t.Id).ToList();
            var now = DateTime.UtcNow;
            var pendingCounts = await _context.TeamInvites
                .AsNoTracking()
                .Where(i => teamIds.Contains(i.TeamId)
                    && i.Status == InviteStatus.Pending && i.ExpiresAt > now)
                .GroupBy(i => i.TeamId)
                .Select(g => new { TeamId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.TeamId, g => g.Count);

            var users = await LoadUsersAsync(teams);

            return new TeamListResponseDTO
            {
                IsSuccess = true,
                Teams = teams.Select(t => ToDTO(t, users, userId,
                    pendingInvites: pendingCounts.GetValueOrDefault(t.Id))).ToList()
            };
        }

        public async Task<TeamResponseDTO> GetByIdAsync(int id, string? viewerUserId = null)
        {
            var team = await _context.Teams
                .AsNoTracking()
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .AsSplitQuery()
                .FirstOrDefaultAsync(t => t.Id == id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            var users = await LoadUsersAsync(new List<Team> { team });

            var viewerRunsTournament = await _tournamentAdmins.CanManageAsync(team.TournamentId, viewerUserId);

            return new TeamResponseDTO { IsSuccess = true, Team = await ToDTOWithPendingAsync(team, users, viewerUserId, viewerRunsTournament) };
        }

        public Task<TeamResponseDTO> CreateAsync(CreateTeamDTO createTeamDTO, string userId) =>
            WithRegistrationLockAsync(createTeamDTO.TournamentId,
                () => CreateCoreAsync(createTeamDTO, userId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> CreateCoreAsync(CreateTeamDTO createTeamDTO, string userId)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == createTeamDTO.TournamentId);

            if (tournament is null)
                return new TeamResponseDTO { Message = "Tournament not found!" };

            if (!IsRegistrationOpen(tournament))
                return new TeamResponseDTO { Message = "Registration is not open for this tournament!" };

            var name = createTeamDTO.Name.Trim();

            if (name.Length < 2)
                return new TeamResponseDTO { Message = "The team name is too short!" };


            if (await _context.Teams.AnyAsync(t => t.TournamentId == tournament.Id && t.Name == name))
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };


            if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == tournament.Id && m.UserId == userId))
                return new TeamResponseDTO { Message = "You are already in a team for this tournament!" };

            if (await _tournamentAdmins.CanManageFreshAsync(tournament.Id, userId))
                return new TeamResponseDTO { Message = "You run this tournament, so you cannot play in it!" };

            var team = new Team
            {
                TournamentId = tournament.Id,
                Name = name,
                CaptainUserId = userId,
                JoinCode = await GenerateJoinCodeAsync(),
                Status = TeamStatus.Incomplete,
                CreatedAt = DateTime.UtcNow
            };

            team.Members.Add(new TeamMember
            {
                TournamentId = tournament.Id,
                UserId = userId,
                Role = TeamMemberRole.Captain,
                JoinedAt = DateTime.UtcNow
            });

            _context.Teams.Add(team);
            await CancelOtherInvitesAsync(userId, tournament.Id);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                return new TeamResponseDTO { Message = "Could not create the team, please try again!" };
            }

            team.Tournament = tournament;
            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Team created successfully",
                Team = ToDTO(team, users, userId)
            };
        }

        public async Task<TeamResponseDTO> UpdateAsync(int id, UpdateTeamDTO updateTeamDTO, string userId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(id),
                () => UpdateCoreAsync(id, updateTeamDTO, userId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> UpdateCoreAsync(int id, UpdateTeamDTO updateTeamDTO, string userId)
        {
            var team = await LoadTeamAsync(id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain can edit the team!" };

            if (LeavingMessage(team) is { } leaving)
                return new TeamResponseDTO { Message = leaving };

            // Renaming follows the same gate as every other team write: only while
            // registration is open, so the name is settled before the bracket exists.
            if (team.Tournament is null || !IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = "The team name is locked once registration closes!" };

            var name = updateTeamDTO.Name.Trim();

            // Create refuses a name under two characters; without the same rule here a
            // captain could rename a team to a single letter, or to nothing at all.
            if (name.Length < 2)
                return new TeamResponseDTO { Message = "The team name is too short!" };

            if (await _context.Teams.AnyAsync(t => t.TournamentId == team.TournamentId && t.Id != team.Id && t.Name == name))
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };

            team.Name = name;
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // The team row moved under us, which here means a roster change landed at the same
                // moment. Telling the captain the name is taken would send them chasing the wrong
                // thing, and every other name would "fail" the same way.
                return new TeamResponseDTO { Message = "Someone else changed this team at the same time. Reload the page and try again." };
            }
            catch (DbUpdateException)
            {
                // Two captains renaming at the same moment: the unique index is the real guard, and
                // the loser gets the same answer as the one who checked first.
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };
            }

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Team updated successfully",
                Team = await ToDTOWithPendingAsync(team, users, userId)
            };
        }

        // The admin's way out of a locked name. Deliberately not IsRegistrationOpen:
        // the whole point is that this one still works after registration closed.
        // The unique index stays the real guard on the name, exactly as above.
        // Shared registration lock like every other team write: without
        // it this rename (and the captain transfer below) ran outside
        // the freeze the draw/close take Exclusive, so either could
        // land mid-draw — the bracket built from the old name/captain
        // while the team row already said otherwise.
        public async Task<TeamResponseDTO> RenameAsAdminAsync(int id, UpdateTeamDTO updateTeamDTO, bool canManage) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(id),
                () => RenameAsAdminCoreAsync(id, updateTeamDTO, canManage),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> RenameAsAdminCoreAsync(int id, UpdateTeamDTO updateTeamDTO, bool canManage)
        {
            var team = await LoadTeamAsync(id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (!canManage)
                return new TeamResponseDTO { Message = "Only an admin of this tournament can rename this team!" };

            if (team.Tournament is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has withdrawn from the tournament!" };

            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "The team name is locked once the tournament is finished!" };

            var name = updateTeamDTO.Name.Trim();

            if (name.Length < 2)
                return new TeamResponseDTO { Message = "The team name is too short!" };

            if (await _context.Teams.AnyAsync(t => t.TournamentId == team.TournamentId && t.Id != team.Id && t.Name == name))
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };

            team.Name = name;
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return new TeamResponseDTO { Message = "Someone else changed this team at the same time. Reload the page and try again." };
            }
            catch (DbUpdateException)
            {
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };
            }

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Team name updated",
                Team = await ToDTOWithPendingAsync(team, users, viewerRunsTournament: true)
            };
        }

        public async Task<TeamResponseDTO> DeleteAsync(int id, string userId, bool canManage) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(id),
                () => DeleteCoreAsync(id, userId, canManage),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> DeleteCoreAsync(int id, string userId, bool canManage)
        {
            var team = await LoadTeamAsync(id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            // canManage is a main admin, or a tournament admin of this team's tournament.
            if (!canManage && team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain or an admin can remove the team!" };

            // A withdrawn team that never reached the bracket can still be
            // deleted by an admin: otherwise its captain is trapped in it
            // (cannot leave, cannot join another team) and its name is held
            // forever, which bites when registration is reopened. The
            // in-bracket check below still protects a drawn team.
            if (team.Status == TeamStatus.Withdrawn && !canManage)
                return new TeamResponseDTO { Message = "This team has already withdrawn!" };

            // Deleting a team whose withdrawal is waiting would bypass the admin's
            // decision entirely. The decision is the way out, for the admin too.
            if (team.Status == TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "This team has a withdrawal waiting. Approve or reject it instead of deleting the team." };

            // A team that is in the bracket cannot be deleted: the matches point at it with a
            // Restrict foreign key, so the delete would come back as a 500 halfway through.
            // Withdrawing is the way out for a team that has already been drawn.
            var inBracket = await _context.Matches.AnyAsync(m =>
                m.TournamentId == team.TournamentId &&
                (m.TeamAId == team.Id || m.TeamBId == team.Id || m.WinnerTeamId == team.Id));

            if (inBracket)
                return new TeamResponseDTO { Message = "This team is in the bracket, so it cannot be deleted. Withdraw it instead." };

            // The roster freezes for the captain once registration closes. An
            // admin may still remove a team outright until the draw exists —
            // a fake or ineligible team found after the close must not be
            // forced into the bracket — but once drawn, withdrawal is the
            // only way out so the bracket stays consistent.
            // Finished is final even when no bracket was ever drawn: the
            // admin-until-draw exception below must not resurrect roster
            // changes in a tournament that is already over.
            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "This tournament is already finished." };

            if (!IsRegistrationOpen(team.Tournament)
                && !(canManage && team.Tournament.BracketGeneratedAt is null))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            _context.Teams.Remove(team);
            await _context.SaveChangesAsync();

            return new TeamResponseDTO { IsSuccess = true, Message = "Team removed successfully" };
        }

        public async Task<InviteResponseDTO> InviteAsync(int teamId, CreateInviteDTO createInviteDTO, string userId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(teamId),
                () => InviteCoreAsync(teamId, createInviteDTO, userId),
                () => new InviteResponseDTO { Message = BusyMessage });

        private async Task<InviteResponseDTO> InviteCoreAsync(int teamId, CreateInviteDTO createInviteDTO, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new InviteResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new InviteResponseDTO { Message = "Only the captain can invite players!" };

            if (LeavingMessage(team) is { } leaving)
                return new InviteResponseDTO { Message = leaving };

            if (!IsRegistrationOpen(team.Tournament))
                return new InviteResponseDTO { Message = "Registration is closed for this tournament!" };

            // Canonical form, like registration/profile store it:
            // "Name #tag" typed with spaces around the # used to miss
            // the stored "Name#tag" and answer "no player" for a
            // player who exists. An invalid shape falls back to the
            // trimmed input and misses the same way it always did.
            var riotId = AuthService.NormalizeRiotId(createInviteDTO.RiotId)
                ?? (createInviteDTO.RiotId ?? string.Empty).Trim();

            if (riotId.Length == 0)
                return new InviteResponseDTO { Message = "Enter the player's Riot ID!" };

            var slotsLeft = await InviteSlotsLeftAsync(team);

            if (slotsLeft <= 0)
                return new InviteResponseDTO
                {
                    Message = $"You have used all {MaxTeamSize - team.Members.Count} invite slots. Cancel a pending invite to send another one!"
                };

            // Riot ID only, so the invited player already has an account.
            var invited = await _context.Users.FirstOrDefaultAsync(u => u.RiotId == riotId);

            if (invited is null)
                return new InviteResponseDTO { Message = "No player with this Riot ID. They need an account here first, or share the team join code." };

            if (invited.Id == userId)
                return new InviteResponseDTO { Message = "You are already on this team!" };

            if (team.Members.Any(m => m.UserId == invited.Id))
                return new InviteResponseDTO { Message = "This player is already on your team!" };

            if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == invited.Id))
                return new InviteResponseDTO { Message = "This player is already in a team for this tournament!" };

            if (await _tournamentAdmins.CanManageFreshAsync(team.TournamentId, invited.Id))
                return new InviteResponseDTO { Message = "This player runs this tournament, so they cannot play in it!" };

            var now = DateTime.UtcNow;

            // Close out this team's lapsed invites first, in their own save.
            // The pending-invite unique index cannot see ExpiresAt, so a row
            // left Pending past its expiry would block re-inviting that
            // player forever with a misleading conflict — and the update
            // must land before the insert, not in the same batch.
            var lapsed = await _context.TeamInvites
                .Where(i => i.TeamId == team.Id
                    && i.Status == InviteStatus.Pending
                    && i.ExpiresAt <= now)
                .ToListAsync();
            if (lapsed.Count > 0)
            {
                foreach (var stale in lapsed)
                    stale.Status = InviteStatus.Expired;
                await _context.SaveChangesAsync();
            }

            var duplicate = await _context.TeamInvites.FirstOrDefaultAsync(i => i.TeamId == team.Id
                && i.Status == InviteStatus.Pending
                && i.ExpiresAt > now
                && i.InvitedUserId != null && i.InvitedUserId == invited.Id);

            if (duplicate is not null)
                return new InviteResponseDTO { Message = "This player already has a pending invite from you!" };

            var invite = new TeamInvite
            {
                TeamId = team.Id,
                InvitedUserId = invited.Id,
                InvitedRiotId = invited.RiotId,
                Token = Guid.NewGuid().ToString("N"),
                Status = InviteStatus.Pending,
                CreatedAt = now,
                ExpiresAt = now.AddDays(InviteLifetimeDays)
            };

            _context.TeamInvites.Add(invite);
            // The invite holds a seat, so it serialises against joins and
            // other invites through the team row's token.
            TouchTeam(team);
            await _context.SaveChangesAsync();

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = "Invite sent successfully",
                Invite = ToDTO(invite, team, invited.UserName ?? string.Empty)
            };
        }

        public async Task<InviteListResponseDTO> GetInvitesAsync(int teamId, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new InviteListResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new InviteListResponseDTO { Message = "Only the captain can see the invites!" };

            var invites = await _context.TeamInvites
                .AsNoTracking()
                .Include(i => i.Team)
                .ThenInclude(t => t.Tournament)
                .Where(i => i.TeamId == teamId)
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();

            var users = await LoadInvitedUsersAsync(invites);

            return new InviteListResponseDTO
            {
                IsSuccess = true,
                Invites = invites.Select(i => ToDTO(i, i.Team, NameOf(users, i.InvitedUserId), NameOf(users, i.Team.CaptainUserId))).ToList()
            };
        }

        public async Task<InviteListResponseDTO> GetMyInvitesAsync(string userId)
        {
            var now = DateTime.UtcNow;

            // Only invites that can still be accepted: registration open
            // and the team still in. The rest would only light the badge.
            // Filtered and projected in SQL: including Team.Tournament
            // dragged the whole tournament row — Rules text and all —
            // onto every invite row, then threw most of them away in
            // memory. The predicate mirrors IsRegistrationOpen (and the
            // badge count in AuthService.SessionFlagsAsync) exactly.
            async Task<List<(TeamInvite Invite, Team Team)>> LoadAsync(
                Expression<Func<TeamInvite, bool>> mine)
            {
                var rows = await _context.TeamInvites
                    .AsNoTracking()
                    .Where(i => i.Status == InviteStatus.Pending
                                && i.ExpiresAt > now
                                && i.Team.Status != TeamStatus.Withdrawn
                                && i.Team.Status != TeamStatus.WithdrawalRequested
                                && i.Team.Tournament.Status == TournamentStatus.Registration
                                && i.Team.Tournament.BracketGeneratedAt == null
                                && i.Team.Tournament.RegistrationOpenAt <= now
                                && i.Team.Tournament.RegistrationCloseAt >= now)
                    .Where(mine)
                    .OrderByDescending(i => i.CreatedAt)
                    .Select(i => new
                    {
                        i.Id,
                        i.TeamId,
                        i.InvitedUserId,
                        i.InvitedRiotId,
                        i.InvitedEmail,
                        i.Status,
                        i.CreatedAt,
                        i.ExpiresAt,
                        i.RespondedAt,
                        TeamName = i.Team.Name,
                        i.Team.TournamentId,
                        TournamentName = i.Team.Tournament.Name,
                        i.Team.CaptainUserId,
                    })
                    .ToListAsync();

                return rows.Select(r =>
                {
                    var team = new Team
                    {
                        Id = r.TeamId,
                        Name = r.TeamName,
                        TournamentId = r.TournamentId,
                        CaptainUserId = r.CaptainUserId,
                        Tournament = new Tournament
                        {
                            Id = r.TournamentId,
                            Name = r.TournamentName,
                        },
                    };
                    var invite = new TeamInvite
                    {
                        Id = r.Id,
                        TeamId = r.TeamId,
                        Team = team,
                        InvitedUserId = r.InvitedUserId,
                        InvitedRiotId = r.InvitedRiotId,
                        InvitedEmail = r.InvitedEmail,
                        Status = r.Status,
                        CreatedAt = r.CreatedAt,
                        ExpiresAt = r.ExpiresAt,
                        RespondedAt = r.RespondedAt,
                    };
                    return (invite, team);
                }).ToList();
            }

            // Every invite names an account now, so the user id is the only match.
            var invites = await LoadAsync(
                i => i.InvitedUserId != null && i.InvitedUserId == userId);

            // Sent invites get the same filter: once registration closes
            // or the tournament ends they can never be accepted, so they
            // must not sit in /invites looking actionable.
            var sent = await LoadAsync(i => i.Team.CaptainUserId == userId);

            var users = await LoadInvitedUsersAsync(
                invites.Concat(sent).Select(x => x.Invite).ToList());

            return new InviteListResponseDTO
            {
                IsSuccess = true,
                Invites = invites.Select(x => ToDTO(x.Invite, x.Team,
                    NameOf(users, x.Invite.InvitedUserId),
                    NameOf(users, x.Team.CaptainUserId))).ToList(),
                SentInvites = sent.Select(x => ToDTO(x.Invite, x.Team,
                    NameOf(users, x.Invite.InvitedUserId),
                    NameOf(users, x.Team.CaptainUserId))).ToList()
            };
        }

        public async Task<InviteResponseDTO> AcceptInviteAsync(int inviteId, string userId) =>
            await WithRegistrationLockAsync(await InviteTournamentIdAsync(inviteId),
                () => AcceptInviteCoreAsync(inviteId, userId),
                () => new InviteResponseDTO { Message = BusyMessage });

        private async Task<InviteResponseDTO> AcceptInviteCoreAsync(int inviteId, string userId)
        {
            var invite = await LoadInviteAsync(inviteId);

            if (invite is null)
                return new InviteResponseDTO { Message = "Invite not found!" };

            if (!IsInviteFor(invite, userId))
                return new InviteResponseDTO { Message = "This invite is not for you!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            if (invite.ExpiresAt <= DateTime.UtcNow)
            {
                invite.Status = InviteStatus.Expired;
                await _context.SaveChangesAsync();
                return new InviteResponseDTO { Message = "This invite has expired!" };
            }

            var team = invite.Team;

            if (team.Status is TeamStatus.Withdrawn or TeamStatus.WithdrawalRequested)
                return new InviteResponseDTO { Message = "This team is leaving the tournament, so the invite can no longer be accepted." };

            if (!IsRegistrationOpen(team.Tournament))
                return new InviteResponseDTO { Message = "Registration is closed for this tournament!" };

            if (team.Members.Count >= MaxTeamSize)
                return new InviteResponseDTO { Message = "This team is already full!" };

            if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == userId))
                return new InviteResponseDTO { Message = "You are already in a team for this tournament!" };

            if (await _tournamentAdmins.CanManageFreshAsync(team.TournamentId, userId))
                return new InviteResponseDTO { Message = "You run this tournament, so you cannot play in it!" };

            team.Members.Add(new TeamMember
            {
                TeamId = team.Id,
                TournamentId = team.TournamentId,
                UserId = userId,
                Role = TeamMemberRole.Player,
                JoinedAt = DateTime.UtcNow
            });

            invite.InvitedUserId = userId;
            invite.Status = InviteStatus.Accepted;
            invite.RespondedAt = DateTime.UtcNow;
            await CancelOtherInvitesAsync(userId, team.TournamentId, invite.Id);

            // The member row and the team row go in one save. The team row carries the concurrency
            // token, so two players accepting the last seat at the same moment cannot both win, and
            // the one that loses leaves no half-joined member behind. The shared
            // registration lock (wrapper) serialises against closing/drawing.
            RefreshStatus(team);
            TouchTeam(team);

            await _context.SaveChangesAsync();

            var users = await LoadInvitedUsersAsync(new List<TeamInvite> { invite });

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = "You joined the team",
                Invite = ToDTO(invite, team, NameOf(users, invite.InvitedUserId))
            };
        }

        public async Task<InviteResponseDTO> DeclineInviteAsync(int inviteId, string userId)
        {
            var invite = await LoadInviteAsync(inviteId);

            if (invite is null)
                return new InviteResponseDTO { Message = "Invite not found!" };

            if (!IsInviteFor(invite, userId))
                return new InviteResponseDTO { Message = "This invite is not for you!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            invite.Status = InviteStatus.Declined;
            invite.RespondedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            var users = await LoadInvitedUsersAsync(new List<TeamInvite> { invite });

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = "Invite declined",
                Invite = ToDTO(invite, invite.Team, NameOf(users, invite.InvitedUserId))
            };
        }

        public async Task<InviteResponseDTO> CancelInviteAsync(int inviteId, string userId) =>
            await WithRegistrationLockAsync(await InviteTournamentIdAsync(inviteId),
                () => CancelInviteCoreAsync(inviteId, userId),
                () => new InviteResponseDTO { Message = BusyMessage });

        private async Task<InviteResponseDTO> CancelInviteCoreAsync(int inviteId, string userId)
        {
            var invite = await LoadInviteAsync(inviteId);

            if (invite is null)
                return new InviteResponseDTO { Message = "Invite not found!" };

            if (invite.Team.CaptainUserId != userId)
                return new InviteResponseDTO { Message = "Only the captain can cancel an invite!" };

            // Same freeze as invite/accept/join: a team whose withdrawal
            // is waiting does not change its roster in either direction
            // until the admin decides.
            if (LeavingMessage(invite.Team) is { } leaving)
                return new InviteResponseDTO { Message = leaving };

            // The same freeze Invite/Accept run under, checked inside
            // the shared registration lock above: after the close (or
            // the finish) a pending invite is dead weight, and
            // cancelling it still touched the team row's token on a
            // locked roster. The sent list already hides these.
            if (!IsRegistrationOpen(invite.Team.Tournament))
                return new InviteResponseDTO { Message = "Registration is closed for this tournament!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            invite.Status = InviteStatus.Cancelled;
            invite.RespondedAt = DateTime.UtcNow;
            TouchTeam(invite.Team);
            await _context.SaveChangesAsync();

            var users = await LoadInvitedUsersAsync(new List<TeamInvite> { invite });

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = "Invite cancelled",
                Invite = ToDTO(invite, invite.Team, NameOf(users, invite.InvitedUserId))
            };
        }

        public async Task<TeamResponseDTO> RemoveMemberAsync(int teamId, string memberUserId, string actorUserId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(teamId),
                () => RemoveMemberCoreAsync(teamId, memberUserId, actorUserId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> RemoveMemberCoreAsync(int teamId, string memberUserId, string actorUserId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != actorUserId)
                return new TeamResponseDTO { Message = "Only the captain can remove a player!" };

            if (memberUserId == actorUserId)
                return new TeamResponseDTO { Message = "The captain cannot remove themselves, hand over the team instead!" };

            if (LeavingMessage(team) is { } leaving)
                return new TeamResponseDTO { Message = leaving };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            var member = team.Members.FirstOrDefault(m => m.UserId == memberUserId);

            if (member is null)
                return new TeamResponseDTO { Message = "This player is not on your team!" };

            _context.TeamMembers.Remove(member);
            team.Members.Remove(member);

            // The removed player knows the join code; rotate it in the same
            // save or they can walk straight back in.
            team.JoinCode = await GenerateJoinCodeAsync();
            RefreshStatus(team);
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Player removed from the team. A new join code was generated.",
                Team = await ToDTOWithPendingAsync(team, users, actorUserId)
            };
        }

        public async Task<TeamResponseDTO> LeaveAsync(int teamId, string userId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(teamId),
                () => LeaveCoreAsync(teamId, userId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> LeaveCoreAsync(int teamId, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId == userId)
                return new TeamResponseDTO { Message = "The captain cannot leave the team, remove the team instead!" };

            if (LeavingMessage(team) is { } leaving)
                return new TeamResponseDTO { Message = leaving };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            var member = team.Members.FirstOrDefault(m => m.UserId == userId);

            if (member is null)
                return new TeamResponseDTO { Message = "You are not on this team!" };

            _context.TeamMembers.Remove(member);
            team.Members.Remove(member);

            RefreshStatus(team);
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "You left the team",
                Team = await ToDTOWithPendingAsync(team, users, userId)
            };
        }

        public async Task<TeamResponseDTO> RequestWithdrawalAsync(int teamId, string userId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(teamId),
                () => RequestWithdrawalCoreAsync(teamId, userId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> RequestWithdrawalCoreAsync(int teamId, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain can withdraw the team!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has already withdrawn." };

            if (team.Status == TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "The withdrawal is already waiting for the admin." };

            if (team.Status != TeamStatus.Registered)
                return new TeamResponseDTO { Message = "Only a registered team can withdraw." };

            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "This tournament is already finished." };

            // Withdrawal is the way out once the entry list is frozen. While registration
            // is still open the captain can simply delete the team, and letting a request
            // sit pending through the open window is what allowed the roster to drop
            // below five underneath it.
            if (IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = "Registration is still open, so delete the team instead of withdrawing." };

            team.Status = TeamStatus.WithdrawalRequested;
            team.WithdrawalRequestedAt = DateTime.UtcNow;
            // Serialised against the draw by the shared registration
            // lock the wrapper holds: generating takes it exclusive, so
            // it either sees this request or waits for it to land.
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Withdrawal requested. The admin has to approve it.",
                Team = await ToDTOWithPendingAsync(team, users, userId)
            };
        }

        public async Task<TeamResponseDTO> ApproveWithdrawalAsync(int teamId, string adminUserId)
        {
            var team = await LoadTeamAsync(teamId, includePendingInvites: true);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Status != TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "This team has no withdrawal waiting." };

            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "This tournament is already finished." };

            return await WithdrawTeamAsync(team, adminUserId, forced: false);
        }

        // Disqualify: the admin removes a team without waiting for its
        // captain to ask — a cheating or vanished team mid-tournament used
        // to mean a manual forfeit in every match it reached, upper and
        // lower. Same mechanics as an approved withdrawal from here.
        public async Task<TeamResponseDTO> ForceWithdrawAsync(int teamId, string adminUserId)
        {
            var team = await LoadTeamAsync(teamId, includePendingInvites: true);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has already withdrawn." };

            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "This tournament is already finished." };

            // An incomplete team never entered the bracket: marking it
            // Withdrawn put it in the standings and locked its players
            // into a team that cannot play. Deleting it is the way out.
            if (team.Status == TeamStatus.Incomplete)
                return new TeamResponseDTO { Message = "This team is incomplete and never entered the bracket. Delete it instead of disqualifying it." };

            return await WithdrawTeamAsync(team, adminUserId, forced: true);
        }

        private async Task<TeamResponseDTO> WithdrawTeamAsync(Team team, string adminUserId, bool forced)
        {
            // The status, the approval row and the bracket recompute are one change: a failure
            // between them left a team marked Withdrawn with its open matches never forfeited.
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            // Exclusive registration lock: in-flight joins/creates land
            // first, and no new one starts until the withdrawal resolves,
            // so the bracket recompute below acts on a settled roster.
            await using var registrationLock = await TournamentRegistrationLockScope
                .BeginAsync(_context, team.TournamentId, exclusive: true);
            if (!registrationLock.Acquired)
                return new TeamResponseDTO { Message = BusyMessage };

            // Bracket lock second (registration -> bracket): the
            // resolve below forfeits open matches and may finish the
            // tournament, so it must not race a decisive result
            // resolving from the pre-withdrawal snapshot.
            await using var bracketLock = await TournamentBracketLockScope
                .BeginAsync(_context, team.TournamentId);
            if (!bracketLock.Acquired)
                return new TeamResponseDTO { Message = BusyMessage };

            // Re-read the tournament inside the transaction: the entity was
            // loaded before it, so a finish (or publish) that committed in
            // between is invisible on it. Serializable holds the row until
            // commit, so the state read here is the state acted on.
            var tournamentState = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Id == team.TournamentId)
                .Select(t => new { t.Status, t.BracketPublishedAt, t.RowVersion })
                .FirstOrDefaultAsync();
            if (tournamentState is null || tournamentState.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "This tournament is already finished." };

            // Sync the tracked copy to the fresh row before touching it:
            // touching writes Status back, and writing the pre-transaction
            // value would either revert a publish that just landed or lose
            // on the token for a withdrawal that should simply resolve.
            // The serializable read holds the row, so nothing can move it
            // between this sync and the save.
            team.Tournament.Status = tournamentState.Status;
            team.Tournament.BracketPublishedAt = tournamentState.BracketPublishedAt;
            var rowVersion = _context.Entry(team.Tournament).Property(t => t.RowVersion);
            rowVersion.OriginalValue = tournamentState.RowVersion;
            rowVersion.CurrentValue = tournamentState.RowVersion;

            // Bump the tournament row's token like every other roster write:
            // the draw and status changes write that row, so a generate or
            // finish racing this withdrawal loses with a conflict (or waits
            // on the serializable locks) instead of drawing a team that is
            // leaving into a draft and resolving a forfeit into it, which
            // locked redraw forever.
            TouchTournament(team.Tournament);

            team.Status = TeamStatus.Withdrawn;
            team.WithdrawalApprovedByUserId = adminUserId;
            // Its pending invites die with it instead of holding seats and
            // lighting badges for a team that is out.
            foreach (var invite in team.Invites.Where(i => i.Status == InviteStatus.Pending))
            {
                invite.Status = InviteStatus.Cancelled;
                invite.RespondedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync();

            // A withdrawal counts as a loss once play has started: the bracket resolves
            // every open match to the other team, and the tournament may be over as a
            // result. Before the bracket is published there is no play to resolve, and
            // resolving anyway wrote forfeits and result logs into a draft, which then
            // blocked redrawing it without the withdrawn team forever (and could even
            // finish an unpublished two-team tournament). Publishing resolves it then,
            // if the admin publishes this draw instead of redrawing.
            bool published = tournamentState.BracketPublishedAt is not null;
            if (published)
            {
                await BracketResolver.ResolveAsync(_context, team.TournamentId, adminUserId);
                await SyncTournamentStatusAsync(team.TournamentId);
            }

            // The commit evicts the public cache (the saves above
            // touched team/invites/matches); no explicit bump.
            await transaction.CommitAsync();

            // Every match the team stood in, plus their downstream
            // closures: its open matches just became forfeits, the
            // survivors were placed onward (possibly through byes),
            // and vetoes on those matches were cancelled. Those
            // rooms refetch live instead of showing the withdrawn
            // team until a manual refresh. One ids/links projection.
            var links = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == team.TournamentId)
                .Select(m => new
                {
                    m.Id, m.TeamAId, m.TeamBId, m.NextMatchId, m.LoserNextMatchId
                })
                .ToListAsync();
            var stubs = links.Select(l => new Match
            {
                Id = l.Id,
                TeamAId = l.TeamAId,
                TeamBId = l.TeamBId,
                NextMatchId = l.NextMatchId,
                LoserNextMatchId = l.LoserNextMatchId,
            }).ToList();
            var byId = stubs.ToDictionary(m => m.Id);
            var affected = new HashSet<int>();
            foreach (var seed in stubs.Where(
                         m => m.TeamAId == team.Id || m.TeamBId == team.Id))
            {
                affected.Add(seed.Id);
                affected.UnionWith(BracketResolver.DownstreamIds(byId, seed));
            }

            var users = await LoadUsersAsync(new List<Team> { team });
            var verb = forced ? "Team disqualified." : "Withdrawal approved.";

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = published
                    ? verb + " The team is out and its open matches are forfeits."
                    : verb + " The team is out; redraw the bracket without it, " +
                      "or publish and its matches become forfeits.",
                Team = ToDTO(team, users, adminUserId, viewerRunsTournament: true),
                AffectedMatchIds = affected.ToList()
            };
        }

        // Handing the team over: only the captain can act in the veto and the
        // match chat, so a captain who cannot play used to lock the whole
        // roster out. The captain may hand over, and an admin may move it
        // when the captain is the one who vanished. Any time before the
        // tournament ends — mid-tournament is exactly when it is needed.
        // Not the plain WithRegistrationLockAsync wrapper: the chat
        // eviction below must run after the lock scope commits, and
        // the wrapper commits only once the core returns. Evicting
        // inside the core kicked the old captain out of the rooms
        // while the handover could still roll back (they stayed
        // captain, just evicted) and held the registration lock and
        // the team row locks across the SignalR group removals.
        // The core therefore hands the eviction facts back, the
        // scope commits, and only then does the eviction run —
        // the same after-the-save shape as tournament-admin removal.
        public async Task<TeamResponseDTO> TransferCaptainAsync(
            int teamId, TransferCaptainDTO dto, string actorUserId, bool canManage)
        {
            var tournamentId = await TeamTournamentIdAsync(teamId);
            if (tournamentId is null)
            {
                // No team, so no lock to take and nothing to evict;
                // the core answers "not found" exactly as before.
                var (missing, _) = await TransferCaptainCoreAsync(
                    teamId, dto, actorUserId, canManage);
                return missing;
            }

            TeamResponseDTO result;
            (string OldCaptainUserId, int TournamentId, int TeamId)? eviction;
            await using (var scope = await TournamentRegistrationLockScope
                .BeginAsync(_context, tournamentId.Value, exclusive: false))
            {
                if (!scope.Acquired)
                    return new TeamResponseDTO { Message = BusyMessage };

                (result, eviction) = await TransferCaptainCoreAsync(
                    teamId, dto, actorUserId, canManage);
                await scope.CommitAsync();
            }

            if (eviction is { } pending)
                await RevokeOldCaptainAsync(pending);

            return result;
        }

        private async Task<(TeamResponseDTO Result,
            (string OldCaptainUserId, int TournamentId, int TeamId)? Eviction)>
            TransferCaptainCoreAsync(
            int teamId, TransferCaptainDTO dto, string actorUserId, bool canManage)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return (new TeamResponseDTO { Message = "Team not found!" }, null);

            if (!canManage && team.CaptainUserId != actorUserId)
                return (new TeamResponseDTO { Message = "Only the captain or an admin can hand over the team!" }, null);

            if (team.Status == TeamStatus.Withdrawn)
                return (new TeamResponseDTO { Message = "This team has withdrawn from the tournament!" }, null);

            if (team.Tournament.Status == TournamentStatus.Finished)
                return (new TeamResponseDTO { Message = "This tournament is already finished." }, null);

            if (dto.NewCaptainUserId == team.CaptainUserId)
                return (new TeamResponseDTO { Message = "That player is already the captain!" }, null);

            if (team.Members.All(m => m.UserId != dto.NewCaptainUserId))
                return (new TeamResponseDTO { Message = "The new captain has to be on the team!" }, null);

            var oldCaptainUserId = team.CaptainUserId;

            // CaptainUserId is the authority every permission checks; the
            // member rows carry the same fact for display, so both move.
            foreach (var member in team.Members)
                member.Role = member.UserId == dto.NewCaptainUserId
                    ? TeamMemberRole.Captain
                    : TeamMemberRole.Player;
            team.CaptainUserId = dto.NewCaptainUserId;
            // The old captain knows the join code; rotate it with the handover.
            team.JoinCode = await GenerateJoinCodeAsync();
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return (new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Captaincy handed over. A new join code was generated.",
                Team = await ToDTOWithPendingAsync(team, users, actorUserId, viewerRunsTournament: canManage)
            }, (oldCaptainUserId, team.TournamentId, team.Id));
        }

        // After the handover commits (see TransferCaptainAsync): the
        // old captain loses this team's match rooms now, not at the
        // next hub sweep — they may be sitting in one reading the
        // lobby code. Scoped to this team's matches (their other
        // tournaments' rooms stay), and skipped if they run this
        // tournament as an admin, which keeps the rooms legitimately.
        // Best-effort; the sweep backstops.
        private async Task RevokeOldCaptainAsync(
            (string OldCaptainUserId, int TournamentId, int TeamId) eviction)
        {
            if (_chatRevoker is null
                || await _tournamentAdmins.CanManageAsync(
                    eviction.TournamentId, eviction.OldCaptainUserId))
                return;

            var matchIds = await _context.Matches.AsNoTracking()
                .Where(m => m.TournamentId == eviction.TournamentId
                    && (m.TeamAId == eviction.TeamId || m.TeamBId == eviction.TeamId))
                .Select(m => m.Id)
                .ToListAsync();
            await _chatRevoker.RevokeUserFromMatchesAsync(
                eviction.OldCaptainUserId, matchIds);
        }

        public async Task<TeamResponseDTO> RejectWithdrawalAsync(int teamId, string adminUserId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(teamId),
                () => RejectWithdrawalCoreAsync(teamId, adminUserId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> RejectWithdrawalCoreAsync(int teamId, string adminUserId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Status != TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "This team has no withdrawal waiting." };

            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "This tournament is already finished." };

            // Back to whatever the roster actually supports, not blindly to Registered:
            // a team that dropped below five while the request was waiting is incomplete,
            // and calling it registered would put a short roster in the draw.
            team.Status = team.Members.Count >= MinTeamSize
                ? TeamStatus.Registered
                : TeamStatus.Incomplete;
            team.WithdrawalRequestedAt = null;
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = team.Status == TeamStatus.Registered
                    ? "Withdrawal rejected. The team stays in."
                    : "Withdrawal rejected, but the roster is below five, so the team is incomplete.",
                Team = await ToDTOWithPendingAsync(team, users, adminUserId, viewerRunsTournament: true)
            };
        }

        public async Task<TeamResponseDTO> JoinByCodeAsync(JoinTeamByCodeDTO joinTeamByCodeDTO, string userId)
        {
            var code = NormalizeJoinCode(joinTeamByCodeDTO?.Code);
            var tournamentId = code.Length == 0
                ? null
                : await _context.Teams.AsNoTracking()
                    .Where(t => t.JoinCode == code)
                    .Select(t => (int?)t.TournamentId)
                    .FirstOrDefaultAsync();
            return await WithRegistrationLockAsync(tournamentId,
                () => JoinByCodeCoreAsync(joinTeamByCodeDTO, userId),
                () => new TeamResponseDTO { Message = BusyMessage });
        }

        private async Task<TeamResponseDTO> JoinByCodeCoreAsync(JoinTeamByCodeDTO? joinTeamByCodeDTO, string userId)
        {
            var code = NormalizeJoinCode(joinTeamByCodeDTO?.Code);

            if (code.Length == 0)
                return new TeamResponseDTO { Message = "Enter the join code your captain gave you!" };

            var team = await _context.Teams
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .AsSplitQuery()
                .FirstOrDefaultAsync(t => t.JoinCode == code);

            if (team is null)
                return new TeamResponseDTO { Message = "No team has this join code. Check it with your captain!" };

            if (team.Status is TeamStatus.Withdrawn or TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "This team is leaving the tournament, so nobody can join it." };

            if (team.Tournament is null || team.Tournament.Status == TournamentStatus.Draft)
                return new TeamResponseDTO { Message = "Registration has not opened for this tournament yet!" };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = "Registration is closed for this tournament, the roster is locked!" };

            if (team.Members.Any(m => m.UserId == userId)
                || await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == userId))
                return new TeamResponseDTO { Message = "You are already in a team for this tournament!" };

            if (await _tournamentAdmins.CanManageFreshAsync(team.TournamentId, userId))
                return new TeamResponseDTO { Message = "You run this tournament, so you cannot play in it!" };

            if (team.Members.Count >= MaxTeamSize)
                return new TeamResponseDTO { Message = "This team is already full!" };

            // A pending invite holds its seat: open slots are the roster cap minus
            // members minus pending invites, and a code must not take a seat an
            // invited player is waiting on. The captain frees one by cancelling it.
            // The player's own invite is their seat, though: joining by code
            // with it pending used to be refused by the very seat held for them.
            var ownInvite = await _context.TeamInvites.FirstOrDefaultAsync(i =>
                i.TeamId == team.Id
                && i.InvitedUserId != null && i.InvitedUserId == userId
                && i.Status == InviteStatus.Pending
                && i.ExpiresAt > DateTime.UtcNow);
            if (ownInvite is null && await InviteSlotsLeftAsync(team) <= 0)
                return new TeamResponseDTO { Message = "Every open seat is held by a pending invite. Ask the captain to cancel an invite to free one!" };

            // No same-Riot-ID check here: AspNetUsers.RiotId is globally
            // unique, so another member cannot hold the joiner's Riot ID.

            // Joining leaves every pending email or Riot ID invite on the team untouched.
            team.Members.Add(new TeamMember
            {
                TeamId = team.Id,
                TournamentId = team.TournamentId,
                UserId = userId,
                Role = TeamMemberRole.Player,
                JoinedAt = DateTime.UtcNow
            });

            // Five members flips the team to Registered, exactly like an accepted invite.
            RefreshStatus(team);
            TouchTeam(team);
            if (ownInvite is not null)
            {
                ownInvite.Status = InviteStatus.Accepted;
                ownInvite.RespondedAt = DateTime.UtcNow;
            }
            await CancelOtherInvitesAsync(userId, team.TournamentId, ownInvite?.Id);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Two players redeemed the same code at the same moment: the unique
                // index on (TournamentId, UserId) is the real guard, so ask for a retry.
                return new TeamResponseDTO { Message = "You could not join this team. Refresh the page and try again!" };
            }

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = $"You joined {team.Name}",
                Team = await ToDTOWithPendingAsync(team, users, userId)
            };
        }

        public async Task<TeamResponseDTO> RotateJoinCodeAsync(int teamId, string userId) =>
            await WithRegistrationLockAsync(await TeamTournamentIdAsync(teamId),
                () => RotateJoinCodeCoreAsync(teamId, userId),
                () => new TeamResponseDTO { Message = BusyMessage });

        private async Task<TeamResponseDTO> RotateJoinCodeCoreAsync(int teamId, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain can change the join code!" };

            if (LeavingMessage(team) is { } leaving)
                return new TeamResponseDTO { Message = leaving };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            team.JoinCode = await GenerateJoinCodeAsync();
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "New join code generated",
                Team = await ToDTOWithPendingAsync(team, users, userId)
            };
        }

        // Force the team row into the UPDATE so its RowVersion is checked
        // even when no column value actually changed (a sixth member joining
        // a Registered team, an invite sent or cancelled). Roster-size races
        // then lose with a conflict instead of breaking the cap.
        // A team on its way out is frozen: no roster or name changes while a
        // withdrawal waits, and none after it lands. Without this, reopening
        // registration let players leave a withdrawn team one by one while
        // its captain stayed trapped in it forever.
        private static string? LeavingMessage(Team team) => team.Status switch
        {
            TeamStatus.Withdrawn => "This team has withdrawn from the tournament!",
            TeamStatus.WithdrawalRequested =>
                "This team has a withdrawal waiting for the admin, so it cannot be changed.",
            _ => null
        };

        // Once a player is in a team (or runs the tournament) every other
        // pending invite of theirs in it is dead weight: it holds a seat on
        // another roster and keeps their invite badge lit. Cancel them in
        // the same save as the join.
        private async Task CancelOtherInvitesAsync(string userId, int tournamentId, int? exceptInviteId = null)
        {
            var others = await _context.TeamInvites
                .Where(i => i.InvitedUserId != null && i.InvitedUserId == userId
                    && i.Status == InviteStatus.Pending
                    && i.Team.TournamentId == tournamentId
                    && (exceptInviteId == null || i.Id != exceptInviteId.Value))
                .ToListAsync();
            foreach (var other in others)
            {
                other.Status = InviteStatus.Cancelled;
                other.RespondedAt = DateTime.UtcNow;
            }
        }

        private const string BusyMessage =
            "The tournament is busy right now, please try again in a moment!";

        // Player operations run under the shared registration lock:
        // parallel with each other, serialised only against the
        // exclusive freeze operations (close/draw/publish/withdrawal
        // approval). The core re-reads everything inside the lock, so
        // its registration-open and roster checks act on settled state.
        // Commit even on a failure DTO: some failure paths write on
        // purpose (expiring a lapsed invite), exactly as they did
        // before the wrapper existed.
        private async Task<T> WithRegistrationLockAsync<T>(
            int? tournamentId, Func<Task<T>> core, Func<T> busy)
        {
            if (tournamentId is null)
                return await core();

            await using var scope = await TournamentRegistrationLockScope
                .BeginAsync(_context, tournamentId.Value, exclusive: false);
            if (!scope.Acquired)
                return busy();

            var result = await core();
            await scope.CommitAsync();
            return result;
        }

        private async Task<int?> TeamTournamentIdAsync(int teamId) =>
            await _context.Teams.AsNoTracking()
                .Where(t => t.Id == teamId)
                .Select(t => (int?)t.TournamentId)
                .FirstOrDefaultAsync();

        private async Task<int?> InviteTournamentIdAsync(int inviteId) =>
            await _context.TeamInvites.AsNoTracking()
                .Where(i => i.Id == inviteId)
                .Select(i => (int?)i.Team.TournamentId)
                .FirstOrDefaultAsync();

        private void TouchTeam(Team team) =>
            _context.Entry(team).Property(t => t.Status).IsModified = true;

        // Only the withdrawal resolution still touches the tournament
        // row: it is an admin operation under the exclusive registration
        // lock, and the token keeps it serialised against admin edits
        // (status/banner) that do not take that lock. Player operations
        // must NOT touch it — that was the registration-open collision
        // storm; they serialise through the shared lock instead.
        private void TouchTournament(Tournament tournament) =>
            _context.Entry(tournament).Property(t => t.Status).IsModified = true;

        private async Task SyncTournamentStatusAsync(int tournamentId)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);
            if (tournament is null) return;

            if (await BracketResolver.AllMatchesFinishedAsync(_context, tournamentId) &&
                tournament.Status != TournamentStatus.Finished)
            {
                tournament.Status = TournamentStatus.Finished;
                await _context.SaveChangesAsync();
            }
        }

        // Invites are opt-in: most callers only ever counted the pending
        // ones for the DTO (ToDTOWithPendingAsync counts them in SQL),
        // and including the collection dragged the team's whole invite
        // history — tokens included — into every roster operation. The
        // withdrawal paths pass true because they cancel the pending
        // rows, and the filtered include loads only those.
        private async Task<Team?> LoadTeamAsync(int id, bool includePendingInvites = false)
        {
            var query = _context.Teams
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .AsQueryable();
            if (includePendingInvites)
                query = query.Include(t => t.Invites
                    .Where(i => i.Status == InviteStatus.Pending));
            return await query
                .AsSplitQuery()
                .FirstOrDefaultAsync(t => t.Id == id);
        }

        // ToDTO's pending count without loading invite history: a team
        // whose Invites were never included would otherwise read as
        // zero pending and overstate its open slots.
        private async Task<TeamDTO> ToDTOWithPendingAsync(
            Team team, Dictionary<string, UserCard> users,
            string? viewerUserId = null, bool viewerRunsTournament = false)
        {
            var now = DateTime.UtcNow;
            var pending = await _context.TeamInvites
                .AsNoTracking()
                .CountAsync(i => i.TeamId == team.Id
                    && i.Status == InviteStatus.Pending && i.ExpiresAt > now);
            return ToDTO(team, users, viewerUserId, viewerRunsTournament, pending);
        }

        private async Task<TeamInvite?> LoadInviteAsync(int id) =>
            await _context.TeamInvites
                .Include(i => i.Team)
                .ThenInclude(t => t.Tournament)
                .Include(i => i.Team)
                .ThenInclude(t => t.Members)
                .FirstOrDefaultAsync(i => i.Id == id);

        private async Task<Dictionary<string, UserCard>> LoadUsersAsync(List<Team> teams)
        {
            var ids = teams
                .SelectMany(t => t.Members)
                .Select(m => m.UserId)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
                return new Dictionary<string, UserCard>();

            return await LoadUserCardsAsync(ids);
        }

        // Whole-tournament user cards via a join on TeamMembers, instead
        // of collecting every member id and sending them back as
        // thousands of SQL parameters in an IN list.
        private async Task<Dictionary<string, UserCard>> LoadTournamentUsersAsync(int tournamentId)
        {
            var cards = await _context.TeamMembers
                .AsNoTracking()
                .Where(m => m.TournamentId == tournamentId)
                .Join(_context.Users.AsNoTracking(),
                    m => m.UserId, u => u.Id,
                    (m, u) => new UserCard(u.Id, u.UserName, u.RiotId, u.DiscordId))
                .Distinct()
                .ToListAsync();
            return cards.ToDictionary(c => c.Id);
        }

        private async Task<Dictionary<string, UserCard>> LoadInvitedUsersAsync(List<TeamInvite> invites)
        {
            // Invited players and the captains who sent the invites, in one
            // query: the page names both.
            var ids = invites
                .Where(i => i.InvitedUserId is not null)
                .Select(i => i.InvitedUserId!)
                .Concat(invites.Select(i => i.Team.CaptainUserId))
                .Distinct()
                .ToList();

            if (ids.Count == 0)
                return new Dictionary<string, UserCard>();

            return await LoadUserCardsAsync(ids);
        }

        // Only the fields a team/invite DTO shows. Loading whole AppUser
        // entities also drags the owned RefreshTokens collection (and every
        // Identity column) into memory for a page that needs four fields.
        private async Task<Dictionary<string, UserCard>> LoadUserCardsAsync(List<string> ids)
        {
            var cards = await _context.Users
                .AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .Select(u => new UserCard(u.Id, u.UserName, u.RiotId, u.DiscordId))
                .ToListAsync();
            return cards.ToDictionary(c => c.Id);
        }

        private sealed record UserCard(string Id, string? UserName, string? RiotId, string? DiscordId);

        private static string NameOf(Dictionary<string, UserCard> users, string? userId)
        {
            if (userId is null || !users.TryGetValue(userId, out var user))
                return string.Empty;

            return user.UserName ?? string.Empty;
        }

        private void RefreshStatus(Team team)
        {
            if (team.Status is TeamStatus.Withdrawn or TeamStatus.WithdrawalRequested)
                return;

            team.Status = team.Members.Count >= MinTeamSize ? TeamStatus.Registered : TeamStatus.Incomplete;

            // The roster size is what two players can race for, and the team's RowVersion is the only
            // thing that makes the loser of that race fail. Without this the team row is untouched
            // when the status does not change (6 members going to 7), so the write carries no token
            // and both players land. Marking the property modified forces the row into the save.
            var entry = _context.Entry(team);

            if (entry.State != EntityState.Detached)
                entry.Property(t => t.Status).IsModified = true;
        }

        private const string RosterLockedMessage =
            "The roster is locked because the tournament has started. Players can no longer be added, removed, or leave.";

        // This used to assign the code in memory and save the whole list. Two members opening the
        // page at the same moment both generated one and the second save overwrote the first, so a
        // captain could hand out a code that no longer worked. Each code is now claimed with a
        // single conditional UPDATE: whoever gets there first wins and nobody overwrites anybody.
        private async Task EnsureJoinCodesAsync(List<Team> teams)
        {
            foreach (var team in teams)
            {
                if (!string.IsNullOrEmpty(team.JoinCode))
                    continue;

                var code = await GenerateJoinCodeAsync();

                var claimed = await _context.Teams
                    .Where(t => t.Id == team.Id && (t.JoinCode == null || t.JoinCode == ""))
                    .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.JoinCode, code));

                team.JoinCode = claimed > 0
                    ? code
                    : await _context.Teams
                        .AsNoTracking()
                        .Where(t => t.Id == team.Id)
                        .Select(t => t.JoinCode)
                        .FirstOrDefaultAsync();
            }
        }

        private async Task<string> GenerateJoinCodeAsync()
        {
            for (var attempt = 0; attempt < 20; attempt++)
            {
                var builder = new System.Text.StringBuilder(JoinCodeLength);

                for (var i = 0; i < JoinCodeLength; i++)
                {
                    var index = System.Security.Cryptography.RandomNumberGenerator.GetInt32(JoinCodeAlphabet.Length);
                    builder.Append(JoinCodeAlphabet[index]);
                }

                var code = builder.ToString();

                // A code is redeemed on its own, with no tournament in the request,
                // so it has to be unique across every team in the database.
                if (!await _context.Teams.AnyAsync(t => t.JoinCode == code))
                    return code;
            }

            // Practically unreachable; the unique index still refuses a duplicate.
            return Guid.NewGuid().ToString("N").Substring(0, JoinCodeLength).ToUpperInvariant();
        }

        private static string NormalizeJoinCode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return string.Empty;

            var cleaned = new string(code.Where(char.IsLetterOrDigit).ToArray());
            return cleaned.ToUpperInvariant();
        }

        private static bool IsRegistrationOpen(Tournament tournament)
        {
            // The draw freezes the entry list: a team that registers after it would count in the
            // tournament but have no place in the bracket and could never get one. Every entry
            // point goes through here, so the check lives here rather than in each of them.
            if (tournament.BracketGeneratedAt is not null)
                return false;

            var now = DateTime.UtcNow;
            return tournament.Status == TournamentStatus.Registration
                && now >= tournament.RegistrationOpenAt
                && now <= tournament.RegistrationCloseAt;
        }

        private async Task<int> InviteSlotsLeftAsync(Team team)
        {
            var now = DateTime.UtcNow;

            var pending = await _context.TeamInvites
                .CountAsync(i => i.TeamId == team.Id && i.Status == InviteStatus.Pending && i.ExpiresAt > now);

            return Math.Max(0, MaxTeamSize - team.Members.Count - pending);
        }

        private static bool IsInviteFor(TeamInvite invite, string userId)
        {
            return invite.InvitedUserId == userId;
        }

        // The join code only ever reaches the captain: every other caller passes no
        // viewer, so the public team list and the match pages stay code free.
        private static TeamDTO ToDTO(Team team, Dictionary<string, UserCard> users, string? viewerUserId = null, bool viewerRunsTournament = false, int? pendingInvites = null) => new TeamDTO
        {
            Id = team.Id,
            TournamentId = team.TournamentId,
            TournamentName = team.Tournament?.Name ?? string.Empty,
            TournamentSlug = team.Tournament?.Slug ?? string.Empty,
            TournamentStatus = team.Tournament?.Status.ToString() ?? string.Empty,
            RegistrationOpen = team.Tournament is not null && IsRegistrationOpen(team.Tournament),
            Name = team.Name,
            CaptainUserId = team.CaptainUserId,
            JoinCode = team.CaptainUserId == viewerUserId ? team.JoinCode : null,
            Status = team.Status.ToString(),
            MemberCount = team.Members.Count,
            MinMembers = MinTeamSize,
            MaxMembers = MaxTeamSize,
            PendingInvites = pendingInvites
                ?? team.Invites.Count(i => i.Status == InviteStatus.Pending && i.ExpiresAt > DateTime.UtcNow),
            InviteSlotsLeft = Math.Max(0, MaxTeamSize - team.Members.Count
                - (pendingInvites
                    ?? team.Invites.Count(i => i.Status == InviteStatus.Pending && i.ExpiresAt > DateTime.UtcNow))),
            CreatedAt = team.CreatedAt,
            // The role is derived from CaptainUserId, the one authority:
            // a stored Role that disagrees (a transfer before this was
            // kept in step) must not put the badge on the wrong player.
            Members = team.Members
                .OrderBy(m => m.UserId == team.CaptainUserId ? 0 : 1)
                .ThenBy(m => m.JoinedAt)
                .Select(m =>
                {
                    users.TryGetValue(m.UserId, out var user);

                    // Riot and Discord ids are contact details, not public profile data. The team
                    // itself and the tournament's admins see them; everyone else gets usernames.
                    var showIdentifiers = viewerRunsTournament
                        || (viewerUserId is not null && team.Members.Any(member => member.UserId == viewerUserId));

                    return new TeamMemberDTO
                    {
                        UserId = m.UserId,
                        UserName = user?.UserName ?? string.Empty,
                        RiotId = showIdentifiers ? (user?.RiotId ?? string.Empty) : string.Empty,
                        DiscordId = showIdentifiers ? (user?.DiscordId ?? string.Empty) : string.Empty,
                        Role = m.UserId == team.CaptainUserId
                            ? nameof(TeamMemberRole.Captain)
                            : nameof(TeamMemberRole.Player),
                        JoinedAt = m.JoinedAt
                    };
                })
                .ToList()
        };

        private static InviteDTO ToDTO(TeamInvite invite, Team team, string invitedUserName, string? captainUserName = null) => new InviteDTO
        {
            Id = invite.Id,
            TeamId = invite.TeamId,
            TeamName = team.Name,
            TournamentId = team.TournamentId,
            TournamentName = team.Tournament?.Name ?? string.Empty,
            InvitedRiotId = invite.InvitedRiotId,
            InvitedEmail = invite.InvitedEmail,
            InvitedUserName = invitedUserName,
            CaptainUserName = captainUserName,
            Status = invite.Status.ToString(),
            CreatedAt = invite.CreatedAt,
            ExpiresAt = invite.ExpiresAt,
            RespondedAt = invite.RespondedAt
        };

    }
}
