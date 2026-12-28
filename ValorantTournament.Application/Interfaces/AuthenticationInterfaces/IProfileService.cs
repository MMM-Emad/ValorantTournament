using ValorantTournament.Application.DTOs.ProfileDTOs;

namespace ValorantTournament.Application.Interfaces.AuthenticationInterfaces
{
    // Every method takes the user id from the caller's claims, never from the
    // request body: a player can only ever edit their own account. The one
    // exception is GetChangesAsync, which the controller gates to main admins.
    public interface IProfileService
    {
        Task<ProfileDTO?> GetAsync(string userId);
        Task<ProfileResponseDTO> UpdateAsync(string userId, UpdateProfileDTO updateDTO);

        // currentRefreshToken is the plain cookie value of the session making the
        // request, so that session survives while every other one is revoked.
        Task<ProfileResponseDTO> ChangePasswordAsync(string userId, ChangeProfilePasswordDTO changeDTO, string? currentRefreshToken,
            CancellationToken cancellationToken = default);

        Task<ProfileResponseDTO> RequestEmailChangeAsync(string userId, RequestEmailChangeDTO requestDTO,
            CancellationToken cancellationToken = default);
        Task<ProfileResponseDTO> ConfirmEmailChangeAsync(string userId, ConfirmEmailChangeDTO confirmDTO, string? currentRefreshToken);

        // Null when no such user exists, so the admin endpoint can answer 404.
        Task<List<ProfileChangeDTO>?> GetChangesAsync(string userId, int take = 50);
    }
}
