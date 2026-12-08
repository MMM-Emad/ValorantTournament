using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs
{
    public class OTPVerificationDTO
    {
        [Required]
        public string Email { get; set; }
        [Required]
        public string OTP { get; set; }
    }
}
