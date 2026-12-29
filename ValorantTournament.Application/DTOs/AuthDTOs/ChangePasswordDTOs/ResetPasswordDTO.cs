using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs
{
    public class ResetPasswordDTO
    {
        [Required]
        [EmailAddress]
        [MaxLength(256)]
        public string Email { get; set; }
        // Bounded: an unbounded code is compared inside OTPService's
        // global lock, so a multi-megabyte string stalls every other
        // player's code check behind it.
        [Required]
        [MaxLength(16)]
        public required string OtpCode { get; set; }
        [Required]
        [MaxLength(128)]
        public required string NewPassword { get; set; }
    }
}
