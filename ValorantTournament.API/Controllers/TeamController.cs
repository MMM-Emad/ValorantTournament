using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using ValorantTournament.API.Authorization;
using ValorantTournament.API.Hubs;
using ValorantTournament.API.RateLimiting;
using ValorantTournament.Application.DTOs.TeamDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Wrappers;

namespace ValorantTournament.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class TeamController : ControllerBase
    {
        private readonly ITeamService _teamService;
        private readonly ITournamentAdminService _tournamentAdmins;
        private readonly IHubContext<MatchChatHub> _hub;

        public TeamController(ITeamService teamService, ITournamentAdminService tournamentAdmins,
            IHubContext<MatchChatHub> hub)
        {
            _teamService = teamService;
            _tournamentAdmins = tournamentAdmins;
            _hub = hub;
        }

        [HttpGet("tournament/{tournamentId:int}")]
        public async Task<IActionResult> GetByTournament(int tournamentId)
        {
            var result = await _teamService.GetByTournamentAsync(tournamentId, CurrentUserId);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var result = await _teamService.GetByIdAsync(id, CurrentUserId);

            if (!result.IsSuccess)
            {
                var notFound = ApiResponse.NotFound(result.Message);
                return NotFound(notFound);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [Authorize]
        [HttpGet("mine")]
        public async Task<IActionResult> GetMine()
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.GetMineAsync(userId);
            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateTeamDTO createTeamDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.CreateAsync(createTeamDTO, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Team created successfully");
            return Ok(response);
        }

        [Authorize]
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateTeamDTO updateTeamDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.UpdateAsync(id, updateTeamDTO, userId);

            if (!result.IsSuccess)
            {
                if (result.Team is null && result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Updated("Team updated successfully");
            return Ok(response);
        }

        // A main admin or this team's tournament admin. Same scope helper the delete
        // endpoint uses, and the service re-checks the finished lock.
        [Authorize]
        [RequireTournamentAdmin(TournamentScope.Team)]
        [HttpPut("{id:int}/name")]
        public async Task<IActionResult> Rename(int id, [FromBody] UpdateTeamDTO updateTeamDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var canManage = await _tournamentAdmins.CanManageTeamAsync(id, userId);
            var result = await _teamService.RenameAsAdminAsync(id, updateTeamDTO, canManage);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Team name updated");
            return Ok(response);
        }

        [Authorize]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var canManage = await _tournamentAdmins.CanManageTeamAsync(id, userId);
            var result = await _teamService.DeleteAsync(id, userId, canManage);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success("Team removed successfully");
            return Ok(response);
        }

        [Authorize]
        [HttpGet("{id:int}/invites")]
        public async Task<IActionResult> GetInvites(int id)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.GetInvitesAsync(id, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [Authorize]
        [HttpGet("invites/mine")]
        public async Task<IActionResult> GetMyInvites()
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.GetMyInvitesAsync(userId);
            var response = ApiResponse.Success(result);
            return Ok(response);
        }

        [Authorize]
        [EnableRateLimiting(RateLimitPolicies.TeamWrite)]
        [HttpPost("{id:int}/invites")]
        public async Task<IActionResult> Invite(int id, [FromBody] CreateInviteDTO createInviteDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.InviteAsync(id, createInviteDTO, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Created("Invite sent successfully");
            return Ok(response);
        }

        [Authorize]
        [HttpPost("invites/{inviteId:int}/accept")]
        public async Task<IActionResult> AcceptInvite(int inviteId)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.AcceptInviteAsync(inviteId, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "You joined the team");
            return Ok(response);
        }

        [Authorize]
        [HttpPost("invites/{inviteId:int}/decline")]
        public async Task<IActionResult> DeclineInvite(int inviteId)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.DeclineInviteAsync(inviteId, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Invite declined");
            return Ok(response);
        }

        [Authorize]
        [HttpDelete("invites/{inviteId:int}")]
        public async Task<IActionResult> CancelInvite(int inviteId)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.CancelInviteAsync(inviteId, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success("Invite cancelled");
            return Ok(response);
        }

        [Authorize]
        [HttpDelete("{id:int}/members/{memberUserId}")]
        public async Task<IActionResult> RemoveMember(int id, string memberUserId)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.RemoveMemberAsync(id, memberUserId, userId);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Player removed from the team");
            return Ok(response);
        }

        [Authorize]
        [HttpPost("{id:int}/leave")]
        public async Task<IActionResult> Leave(int id)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.LeaveAsync(id, userId);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "You left the team");
            return Ok(response);
        }

        [Authorize]
        [HttpPost("{id:int}/withdraw")]
        public async Task<IActionResult> Withdraw(int id)
        {
            var result = await _teamService.RequestWithdrawalAsync(id, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Withdrawal requested");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Team)]
        [HttpPost("{id:int}/withdraw/approve")]
        public async Task<IActionResult> ApproveWithdrawal(int id)
        {
            var result = await _teamService.ApproveWithdrawalAsync(id, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            // The team's open matches just became forfeits and the
            // survivors moved downstream; those rooms refetch live.
            await MatchChatHub.BroadcastChangedAsync(_hub, result.AffectedMatchIds);
            var response = ApiResponse.Success(result, "Withdrawal approved");
            return Ok(response);
        }

        [RequireTournamentAdmin(TournamentScope.Team)]
        [HttpPost("{id:int}/withdraw/reject")]
        public async Task<IActionResult> RejectWithdrawal(int id)
        {
            var result = await _teamService.RejectWithdrawalAsync(id, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Withdrawal rejected");
            return Ok(response);
        }

        // Disqualify: no captain request needed. Same admin scope as
        // approving a withdrawal.
        [RequireTournamentAdmin(TournamentScope.Team)]
        [HttpPost("{id:int}/disqualify")]
        public async Task<IActionResult> Disqualify(int id)
        {
            var result = await _teamService.ForceWithdrawAsync(id, CurrentUserId!);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            await MatchChatHub.BroadcastChangedAsync(_hub, result.AffectedMatchIds);
            var response = ApiResponse.Success(result, "Team disqualified");
            return Ok(response);
        }

        // The captain hands over, or an admin moves captaincy when the
        // captain vanished. The service checks which of the two this is.
        [Authorize]
        [HttpPost("{id:int}/captain")]
        public async Task<IActionResult> TransferCaptain(int id, [FromBody] TransferCaptainDTO dto)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var canManage = await _tournamentAdmins.CanManageTeamAsync(id, userId);
            var result = await _teamService.TransferCaptainAsync(id, dto, userId, canManage);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Captaincy handed over");
            return Ok(response);
        }

        [Authorize]
        [EnableRateLimiting(RateLimitPolicies.TeamWrite)]
        [HttpPost("join")]
        public async Task<IActionResult> Join([FromBody] JoinTeamByCodeDTO joinTeamByCodeDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.JoinByCodeAsync(joinTeamByCodeDTO, userId);

            if (!result.IsSuccess)
            {
                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "You joined the team");
            return Ok(response);
        }

        [Authorize]
        [HttpPost("{id:int}/join-code")]
        public async Task<IActionResult> RotateJoinCode(int id)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var result = await _teamService.RotateJoinCodeAsync(id, userId);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "New join code generated");
            return Ok(response);
        }

        private string? CurrentUserId =>
            User.FindFirstValue("uid")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? User.FindFirstValue("nameid");
    }
}
