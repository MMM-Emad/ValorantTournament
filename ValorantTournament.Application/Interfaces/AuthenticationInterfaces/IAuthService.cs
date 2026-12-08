using ValorantTournament.Application.DTOs.AuthDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs;

namespace ValorantTournament.Application.Interfaces.AuthenticationInterfaces
{
    public interface IAuthService
    {
        Task<RegisterResponseDTO> RegisterAsync(RegisterDTO registerDTO);
        Task<LoginResponseDTO> LoginAsync(LoginDTO loginDto);
        Task<ForgotPasswordResponseDTO> ForgotPasswordAsync(ForgotPasswordDTO forgotPasswordDTO);
        Task<ResetPasswordResponseDTO> ResetPasswordAsync(ResetPasswordDTO resetPasswordDto);
        Task<AddAdminResponseDTO> AddAdminAsync(AddAdminDTO addAdminDTO);
        Task<bool> RevokeTokenAsync(string token);
        Task<SendOtpResponseDTO> SendOTPAsync(ResendOtpDTO resendOtpDTO);
        Task<OTPVerificationResponseDTO> VerifyOTPAsync(OTPVerificationDTO otpVerificationDTO);
        Task<LoginResponseDTO> LoginWithRefreshTokenAsync(string token);

    }
}
