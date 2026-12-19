using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ValorantTournament.Application.DTOs.TeamDTOs;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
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
        private readonly IEmailService _emailService;
        private readonly string _frontendUrl;

        public TeamService(AppDbContext context, IEmailService emailService, IConfiguration configuration)
        {
            _context = context;
            _emailService = emailService;
            _frontendUrl = (configuration["FrontendUrl"] ?? "http://localhost:5173").TrimEnd('/');
        }

        public async Task<TeamListResponseDTO> GetByTournamentAsync(int tournamentId)
        {
            var tournamentExists = await _context.Tournaments.AnyAsync(t => t.Id == tournamentId);

            if (!tournamentExists)
                return new TeamListResponseDTO { Message = "Tournament not found!" };

            var teams = await _context.Teams
                .AsNoTracking()
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .Where(t => t.TournamentId == tournamentId)
                .OrderBy(t => t.Name)
                .ToListAsync();

            var users = await LoadUsersAsync(teams);

            return new TeamListResponseDTO
            {
                IsSuccess = true,
                Teams = teams.Select(t => ToDTO(t, users)).ToList()
            };
        }

        public async Task<TeamListResponseDTO> GetMineAsync(string userId)
        {
            var teams = await _context.Teams
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .Where(t => t.Members.Any(m => m.UserId == userId))
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync();

            // A team created before join codes existed gets one here, the first time
            // one of its members opens this page, so no backfill migration is needed.
            if (await EnsureJoinCodesAsync(teams))
                await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(teams);

            return new TeamListResponseDTO
            {
                IsSuccess = true,
                Teams = teams.Select(t => ToDTO(t, users, userId)).ToList()
            };
        }

        public async Task<TeamResponseDTO> GetByIdAsync(int id)
        {
            var team = await _context.Teams
                .AsNoTracking()
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .FirstOrDefaultAsync(t => t.Id == id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO { IsSuccess = true, Team = ToDTO(team, users) };
        }

        public async Task<TeamResponseDTO> CreateAsync(CreateTeamDTO createTeamDTO, string userId)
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

        public async Task<TeamResponseDTO> UpdateAsync(int id, UpdateTeamDTO updateTeamDTO, string userId)
        {
            var team = await LoadTeamAsync(id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain can edit the team!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has withdrawn from the tournament!" };

            var name = updateTeamDTO.Name.Trim();

            if (await _context.Teams.AnyAsync(t => t.TournamentId == team.TournamentId && t.Id != team.Id && t.Name == name))
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };

            team.Name = name;
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Team updated successfully",
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> DeleteAsync(int id, string userId, bool isAdmin)
        {
            var team = await LoadTeamAsync(id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (!isAdmin && team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain or an admin can remove the team!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has already withdrawn!" };

            // Once the tournament is running the roster is frozen, for the admin too.
            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            _context.Teams.Remove(team);
            await _context.SaveChangesAsync();

            return new TeamResponseDTO { IsSuccess = true, Message = "Team removed successfully" };
        }

        public async Task<InviteResponseDTO> InviteAsync(int teamId, CreateInviteDTO createInviteDTO, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new InviteResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new InviteResponseDTO { Message = "Only the captain can invite players!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new InviteResponseDTO { Message = "This team has withdrawn from the tournament!" };

            if (!IsRegistrationOpen(team.Tournament))
                return new InviteResponseDTO { Message = "Registration is closed for this tournament!" };

            var email = (createInviteDTO.Email ?? string.Empty).Trim().ToLowerInvariant();
            var riotId = (createInviteDTO.RiotId ?? string.Empty).Trim();

            if (email.Length == 0 && riotId.Length == 0)
                return new InviteResponseDTO { Message = "Enter an email or a Riot ID!" };

            if (email.Length > 0 && !IsValidEmail(email))
                return new InviteResponseDTO { Message = "Enter a valid email address!" };

            var slotsLeft = await InviteSlotsLeftAsync(team);

            if (slotsLeft <= 0)
                return new InviteResponseDTO
                {
                    Message = $"You have used all {MaxTeamSize - team.Members.Count} invite slots. Cancel a pending invite to send another one!"
                };

            AppUser? invited;

            if (email.Length > 0)
            {
                invited = await _context.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email);
            }
            else
            {
                invited = await _context.Users.FirstOrDefaultAsync(u => u.RiotId == riotId);

                if (invited is null)
                    return new InviteResponseDTO { Message = "No player with this Riot ID. Invite them by email instead!" };

                email = (invited.Email ?? string.Empty).Trim().ToLowerInvariant();
            }

            if (invited is not null)
            {
                if (invited.Id == userId)
                    return new InviteResponseDTO { Message = "You are already on this team!" };

                if (team.Members.Any(m => m.UserId == invited.Id))
                    return new InviteResponseDTO { Message = "This player is already on your team!" };

                if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == invited.Id))
                    return new InviteResponseDTO { Message = "This player is already in a team for this tournament!" };
            }

            var now = DateTime.UtcNow;

            var duplicate = await _context.TeamInvites.FirstOrDefaultAsync(i => i.TeamId == team.Id
                && i.Status == InviteStatus.Pending
                && i.ExpiresAt > now
                && ((invited != null && i.InvitedUserId == invited.Id)
                    || (i.InvitedUserId == null && email.Length > 0 && i.InvitedEmail == email)));

            if (duplicate is not null)
                return new InviteResponseDTO { Message = "This player already has a pending invite from you!" };

            var invite = new TeamInvite
            {
                TeamId = team.Id,
                InvitedUserId = invited?.Id,
                InvitedEmail = email.Length > 0 ? email : null,
                InvitedRiotId = invited?.RiotId ?? (riotId.Length > 0 ? riotId : null),
                Token = Guid.NewGuid().ToString("N"),
                Status = InviteStatus.Pending,
                CreatedAt = now,
                ExpiresAt = now.AddDays(InviteLifetimeDays)
            };

            _context.TeamInvites.Add(invite);
            await _context.SaveChangesAsync();

            if (email.Length > 0)
                await TrySendInviteEmailAsync(invite, team, email, invited is null);

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = invited is null
                    ? $"Invite sent to {email}. It will be waiting for them once they sign up with that address."
                    : "Invite sent successfully",
                Invite = ToDTO(invite, team, invited?.UserName ?? string.Empty)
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
                Invites = invites.Select(i => ToDTO(i, i.Team, NameOf(users, i.InvitedUserId))).ToList()
            };
        }

        public async Task<InviteListResponseDTO> GetMyInvitesAsync(string userId)
        {
            var me = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
            var email = (me?.Email ?? string.Empty).Trim().ToLowerInvariant();
            var now = DateTime.UtcNow;

            var invites = await _context.TeamInvites
                .AsNoTracking()
                .Include(i => i.Team)
                .ThenInclude(t => t.Tournament)
                .Where(i => i.Status == InviteStatus.Pending
                            && i.ExpiresAt > now
                            && (i.InvitedUserId == userId
                                || (i.InvitedUserId == null && email.Length > 0 && i.InvitedEmail == email)))
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();

            var users = await LoadInvitedUsersAsync(invites);

            return new InviteListResponseDTO
            {
                IsSuccess = true,
                Invites = invites.Select(i => ToDTO(i, i.Team, NameOf(users, i.InvitedUserId))).ToList()
            };
        }

        public async Task<InviteResponseDTO> AcceptInviteAsync(int inviteId, string userId)
        {
            var invite = await LoadInviteAsync(inviteId);

            if (invite is null)
                return new InviteResponseDTO { Message = "Invite not found!" };

            if (!await IsInviteForAsync(invite, userId))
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

            if (!IsRegistrationOpen(team.Tournament))
                return new InviteResponseDTO { Message = "Registration is closed for this tournament!" };

            if (team.Members.Count >= MaxTeamSize)
                return new InviteResponseDTO { Message = "This team is already full!" };

            if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == userId))
                return new InviteResponseDTO { Message = "You are already in a team for this tournament!" };

            _context.TeamMembers.Add(new TeamMember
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

            await _context.SaveChangesAsync();

            var updated = await LoadTeamAsync(team.Id);
            if (updated is not null)
            {
                RefreshStatus(updated);
                await _context.SaveChangesAsync();
            }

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

            if (!await IsInviteForAsync(invite, userId))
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

        public async Task<InviteResponseDTO> CancelInviteAsync(int inviteId, string userId)
        {
            var invite = await LoadInviteAsync(inviteId);

            if (invite is null)
                return new InviteResponseDTO { Message = "Invite not found!" };

            if (invite.Team.CaptainUserId != userId)
                return new InviteResponseDTO { Message = "Only the captain can cancel an invite!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            invite.Status = InviteStatus.Cancelled;
            invite.RespondedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            var users = await LoadInvitedUsersAsync(new List<TeamInvite> { invite });

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = "Invite cancelled",
                Invite = ToDTO(invite, invite.Team, NameOf(users, invite.InvitedUserId))
            };
        }

        public async Task<TeamResponseDTO> RemoveMemberAsync(int teamId, string memberUserId, string actorUserId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != actorUserId)
                return new TeamResponseDTO { Message = "Only the captain can remove a player!" };

            if (memberUserId == actorUserId)
                return new TeamResponseDTO { Message = "The captain cannot remove themselves, hand over the team instead!" };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            var member = team.Members.FirstOrDefault(m => m.UserId == memberUserId);

            if (member is null)
                return new TeamResponseDTO { Message = "This player is not on your team!" };

            _context.TeamMembers.Remove(member);
            team.Members.Remove(member);

            RefreshStatus(team);
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Player removed from the team",
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> LeaveAsync(int teamId, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId == userId)
                return new TeamResponseDTO { Message = "The captain cannot leave the team, remove the team instead!" };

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
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> RequestWithdrawalAsync(int teamId, string userId)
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

            team.Status = TeamStatus.WithdrawalRequested;
            team.WithdrawalRequestedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Withdrawal requested. The admin has to approve it.",
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> ApproveWithdrawalAsync(int teamId, string adminUserId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Status != TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "This team has no withdrawal waiting." };

            team.Status = TeamStatus.Withdrawn;
            team.WithdrawalApprovedByUserId = adminUserId;
            await _context.SaveChangesAsync();

            // A withdrawal counts as a loss: the bracket resolves every open match to the
            // other team, and the tournament may be over as a result.
            await BracketResolver.ResolveAsync(_context, team.TournamentId, adminUserId);
            await SyncTournamentStatusAsync(team.TournamentId);

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Withdrawal approved. The team is out and its open matches are forfeits.",
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> RejectWithdrawalAsync(int teamId, string adminUserId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Status != TeamStatus.WithdrawalRequested)
                return new TeamResponseDTO { Message = "This team has no withdrawal waiting." };

            team.Status = TeamStatus.Registered;
            team.WithdrawalRequestedAt = null;
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Withdrawal rejected. The team stays in.",
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> JoinByCodeAsync(JoinTeamByCodeDTO joinTeamByCodeDTO, string userId)
        {
            var code = NormalizeJoinCode(joinTeamByCodeDTO?.Code);

            if (code.Length == 0)
                return new TeamResponseDTO { Message = "Enter the join code your captain gave you!" };

            var team = await _context.Teams
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .FirstOrDefaultAsync(t => t.JoinCode == code);

            if (team is null)
                return new TeamResponseDTO { Message = "No team has this join code. Check it with your captain!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has withdrawn from the tournament!" };

            if (team.Tournament is null || team.Tournament.Status == TournamentStatus.Draft)
                return new TeamResponseDTO { Message = "Registration has not opened for this tournament yet!" };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = "Registration is closed for this tournament, the roster is locked!" };

            if (team.Members.Any(m => m.UserId == userId)
                || await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == userId))
                return new TeamResponseDTO { Message = "You are already in a team for this tournament!" };

            if (team.Members.Count >= MaxTeamSize)
                return new TeamResponseDTO { Message = "This team is already full!" };

            // A pending invite holds its seat: open slots are the roster cap minus
            // members minus pending invites, and a code must not take a seat an
            // invited player is waiting on. The captain frees one by cancelling it.
            if (await InviteSlotsLeftAsync(team) <= 0)
                return new TeamResponseDTO { Message = "Every open seat is held by a pending invite. Ask the captain to cancel an invite to free one!" };

            var myRiotId = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.RiotId)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(myRiotId))
            {
                var riotIdTaken = await _context.TeamMembers
                    .Where(m => m.TournamentId == team.TournamentId && m.UserId != userId)
                    .Join(_context.Users, m => m.UserId, u => u.Id, (m, u) => u.RiotId)
                    .AnyAsync(r => r == myRiotId);

                if (riotIdTaken)
                    return new TeamResponseDTO { Message = "A player with your Riot ID is already in a team for this tournament!" };
            }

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
                Team = ToDTO(team, users, userId)
            };
        }

        public async Task<TeamResponseDTO> RotateJoinCodeAsync(int teamId, string userId)
        {
            var team = await LoadTeamAsync(teamId);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.CaptainUserId != userId)
                return new TeamResponseDTO { Message = "Only the captain can change the join code!" };

            if (team.Status == TeamStatus.Withdrawn)
                return new TeamResponseDTO { Message = "This team has withdrawn from the tournament!" };

            if (!IsRegistrationOpen(team.Tournament))
                return new TeamResponseDTO { Message = RosterLockedMessage };

            team.JoinCode = await GenerateJoinCodeAsync();
            await _context.SaveChangesAsync();

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "New join code generated",
                Team = ToDTO(team, users, userId)
            };
        }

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

        private async Task<Team?> LoadTeamAsync(int id) =>
            await _context.Teams
                .Include(t => t.Tournament)
                .Include(t => t.Members)
                .Include(t => t.Invites)
                .FirstOrDefaultAsync(t => t.Id == id);

        private async Task<TeamInvite?> LoadInviteAsync(int id) =>
            await _context.TeamInvites
                .Include(i => i.Team)
                .ThenInclude(t => t.Tournament)
                .Include(i => i.Team)
                .ThenInclude(t => t.Members)
                .FirstOrDefaultAsync(i => i.Id == id);

        private async Task<Dictionary<string, AppUser>> LoadUsersAsync(List<Team> teams)
        {
            var ids = teams
                .SelectMany(t => t.Members)
                .Select(m => m.UserId)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
                return new Dictionary<string, AppUser>();

            return await _context.Users
                .AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id);
        }

        private async Task<Dictionary<string, AppUser>> LoadInvitedUsersAsync(List<TeamInvite> invites)
        {
            var ids = invites
                .Where(i => i.InvitedUserId is not null)
                .Select(i => i.InvitedUserId!)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
                return new Dictionary<string, AppUser>();

            return await _context.Users
                .AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id);
        }

        private static string NameOf(Dictionary<string, AppUser> users, string? userId)
        {
            if (userId is null || !users.TryGetValue(userId, out var user))
                return string.Empty;

            return user.UserName ?? string.Empty;
        }

        private static void RefreshStatus(Team team)
        {
            if (team.Status is TeamStatus.Withdrawn or TeamStatus.WithdrawalRequested)
                return;

            team.Status = team.Members.Count >= MinTeamSize ? TeamStatus.Registered : TeamStatus.Incomplete;
        }

        private const string RosterLockedMessage =
            "The roster is locked because the tournament has started. Players can no longer be added, removed, or leave.";

        private async Task<bool> EnsureJoinCodesAsync(List<Team> teams)
        {
            var changed = false;

            foreach (var team in teams)
            {
                if (!string.IsNullOrEmpty(team.JoinCode))
                    continue;

                team.JoinCode = await GenerateJoinCodeAsync();
                changed = true;
            }

            return changed;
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

        private async Task<bool> IsInviteForAsync(TeamInvite invite, string userId)
        {
            if (invite.InvitedUserId == userId)
                return true;

            if (invite.InvitedUserId is not null || string.IsNullOrEmpty(invite.InvitedEmail))
                return false;

            var email = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync();

            return email is not null && email.Trim().ToLowerInvariant() == invite.InvitedEmail;
        }

        private async Task TrySendInviteEmailAsync(TeamInvite invite, Team team, string email, bool needsAccount)
        {
            try
            {
                var captain = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == team.CaptainUserId);
                var captainName = captain?.UserName ?? "The captain";
                var tournamentName = team.Tournament?.Name ?? "the tournament";

                var link = needsAccount
                    ? $"{_frontendUrl}/register?email={Uri.EscapeDataString(email)}&invite={invite.Token}"
                    : $"{_frontendUrl}/team?invite={invite.Token}";

                var action = needsAccount
                    ? "Create your account with this email address and the invite will be waiting for you."
                    : "Open the site, check your invites, and accept or decline.";

                var html = $@"
                            <div style=""font-family:Arial,Helvetica,sans-serif;font-size:15px;line-height:1.6;color:#111"">
                              <p><strong>{System.Net.WebUtility.HtmlEncode(captainName)}</strong> invited you to join
                              <strong>{System.Net.WebUtility.HtmlEncode(team.Name)}</strong>
                              for <strong>{System.Net.WebUtility.HtmlEncode(tournamentName)}</strong>.</p>
                              <p>{action}</p>
                              <p><a href=""{link}"" style=""background:#ff4655;color:#fff;padding:10px 18px;border-radius:6px;text-decoration:none;display:inline-block"">Open the invite</a></p>
                              <p style=""color:#666;font-size:13px"">This invite expires in {InviteLifetimeDays} days.</p>
                            </div>";

                await _emailService.SendEmailAsync(email, $"{team.Name} invited you to {tournamentName}", html);
            }
            catch
            {
                // The invite still stands if the mail fails: it shows up on the site either way.
            }
        }

        private static bool IsValidEmail(string email)
        {
            try
            {
                var addr = new System.Net.Mail.MailAddress(email);
                return addr.Address == email;
            }
            catch
            {
                return false;
            }
        }

        // The join code only ever reaches the captain: every other caller passes no
        // viewer, so the public team list and the match pages stay code free.
        private static TeamDTO ToDTO(Team team, Dictionary<string, AppUser> users, string? viewerUserId = null) => new TeamDTO
        {
            Id = team.Id,
            TournamentId = team.TournamentId,
            TournamentName = team.Tournament?.Name ?? string.Empty,
            TournamentStatus = team.Tournament?.Status.ToString() ?? string.Empty,
            Name = team.Name,
            CaptainUserId = team.CaptainUserId,
            JoinCode = team.CaptainUserId == viewerUserId ? team.JoinCode : null,
            Status = team.Status.ToString(),
            MemberCount = team.Members.Count,
            MinMembers = MinTeamSize,
            MaxMembers = MaxTeamSize,
            PendingInvites = team.Invites.Count(i => i.Status == InviteStatus.Pending && i.ExpiresAt > DateTime.UtcNow),
            InviteSlotsLeft = Math.Max(0, MaxTeamSize - team.Members.Count
                - team.Invites.Count(i => i.Status == InviteStatus.Pending && i.ExpiresAt > DateTime.UtcNow)),
            CreatedAt = team.CreatedAt,
            Members = team.Members
                .OrderBy(m => m.Role)
                .ThenBy(m => m.JoinedAt)
                .Select(m =>
                {
                    users.TryGetValue(m.UserId, out var user);
                    return new TeamMemberDTO
                    {
                        UserId = m.UserId,
                        UserName = user?.UserName ?? string.Empty,
                        RiotId = user?.RiotId ?? string.Empty,
                        DiscordId = user?.DiscordId ?? string.Empty,
                        Role = m.Role.ToString(),
                        JoinedAt = m.JoinedAt
                    };
                })
                .ToList()
        };

        private static InviteDTO ToDTO(TeamInvite invite, Team team, string invitedUserName) => new InviteDTO
        {
            Id = invite.Id,
            TeamId = invite.TeamId,
            TeamName = team.Name,
            TournamentId = team.TournamentId,
            TournamentName = team.Tournament?.Name ?? string.Empty,
            InvitedRiotId = invite.InvitedRiotId,
            InvitedEmail = invite.InvitedEmail,
            InvitedUserName = invitedUserName,
            Status = invite.Status.ToString(),
            CreatedAt = invite.CreatedAt,
            ExpiresAt = invite.ExpiresAt,
            RespondedAt = invite.RespondedAt
        };

    }
}
