using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs
{
    public class ResendOtpDTO
    {
        [Required]
        public string Email { get; set; }
    }
}
