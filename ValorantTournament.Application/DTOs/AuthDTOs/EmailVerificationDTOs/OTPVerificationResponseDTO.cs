namespace ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs
{
    public class OTPVerificationResponseDTO
    {
        public string Message { get; set; }
        public bool IsVerified { get; set; } = false;
    }
}
