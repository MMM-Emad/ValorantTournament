using ValorantTournament.Application.DTOs.AuthDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs;

namespace ValorantTournament.Application.Interfaces.AuthenticationInterfaces
{
    public interface IAuthService
    {
        Task<RegisterResponseDTO> RegisterAsync(RegisterDTO registerDTO);
        Task<LoginResponseDTO> LoginAsync(LoginDTO loginDto, string? clientIp, CancellationToken cancellationToken = default);
        Task<ForgotPasswordResponseDTO> ForgotPasswordAsync(ForgotPasswordDTO forgotPasswordDTO);
        Task<ResetPasswordResponseDTO> ResetPasswordAsync(ResetPasswordDTO resetPasswordDto, CancellationToken cancellationToken = default);
        Task<AddAdminResponseDTO> AddAdminAsync(AddAdminDTO addAdminDTO);
        Task<bool> RevokeTokenAsync(string token);
        Task<LoginResponseDTO> LoginWithRefreshTokenAsync(string token, CancellationToken cancellationToken = default);

    }
}
