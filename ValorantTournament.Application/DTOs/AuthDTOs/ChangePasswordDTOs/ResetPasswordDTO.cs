using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs
{
    public class ResetPasswordDTO
    {
        [Required]
        [EmailAddress]
        [MaxLength(256)]
        public string Email { get; set; }
        [Required]
        public required string OtpCode { get; set; }
        [Required]
        [MaxLength(128)]
        public required string NewPassword { get; set; }
    }
}
