using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs
{
    public class ResetPasswordDTO
    {
        [Required]
        public string Email { get; set; }
        [Required]
        public required string OtpCode { get; set; }
        [Required]
        public required string NewPassword { get; set; }
    }
}
