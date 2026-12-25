using ValorantTournament.Application.DTOs.TeamDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface ITeamService
    {
        Task<TeamListResponseDTO> GetByTournamentAsync(int tournamentId, string? viewerUserId = null);
        Task<TeamListResponseDTO> GetMineAsync(string userId);
        Task<TeamResponseDTO> GetByIdAsync(int id, string? viewerUserId = null);

        Task<TeamResponseDTO> CreateAsync(CreateTeamDTO createTeamDTO, string userId);
        Task<TeamResponseDTO> UpdateAsync(int id, UpdateTeamDTO updateTeamDTO, string userId);

        // The captain's rename is gated on the registration window, so a name typo
        // noticed after it closes has no other way out. An admin of the team's
        // tournament may still fix it, until the tournament is finished.
        Task<TeamResponseDTO> RenameAsAdminAsync(int id, UpdateTeamDTO updateTeamDTO, bool canManage);
        Task<TeamResponseDTO> DeleteAsync(int id, string userId, bool canManage);

        Task<InviteResponseDTO> InviteAsync(int teamId, CreateInviteDTO createInviteDTO, string userId);
        Task<TeamResponseDTO> JoinByCodeAsync(JoinTeamByCodeDTO joinTeamByCodeDTO, string userId);
        Task<TeamResponseDTO> RotateJoinCodeAsync(int teamId, string userId);
        Task<InviteListResponseDTO> GetInvitesAsync(int teamId, string userId);
        Task<InviteListResponseDTO> GetMyInvitesAsync(string userId);
        Task<InviteResponseDTO> AcceptInviteAsync(int inviteId, string userId);
        Task<InviteResponseDTO> DeclineInviteAsync(int inviteId, string userId);
        Task<InviteResponseDTO> CancelInviteAsync(int inviteId, string userId);

        Task<TeamResponseDTO> RemoveMemberAsync(int teamId, string memberUserId, string actorUserId);
        Task<TeamResponseDTO> LeaveAsync(int teamId, string userId);

        Task<TeamResponseDTO> RequestWithdrawalAsync(int teamId, string userId);
        Task<TeamResponseDTO> ApproveWithdrawalAsync(int teamId, string adminUserId);
        Task<TeamResponseDTO> ForceWithdrawAsync(int teamId, string adminUserId);
        Task<TeamResponseDTO> TransferCaptainAsync(int teamId, TransferCaptainDTO dto, string actorUserId, bool canManage);
        Task<TeamResponseDTO> RejectWithdrawalAsync(int teamId, string adminUserId);
    }
}
