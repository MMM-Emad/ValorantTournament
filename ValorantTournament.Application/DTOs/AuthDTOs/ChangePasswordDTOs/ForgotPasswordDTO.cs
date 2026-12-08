using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs
{
    public class ForgotPasswordDTO
    {
        [Required]
        public string Email { get; set; }
    }
}
