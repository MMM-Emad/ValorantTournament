using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs
{
    public class LoginDTO
    {
        [Required, EmailAddress]
        [MaxLength(256)]
        public string Email { get; set; }
        [Required]
        [MaxLength(128)]
        public string Password { get; set; }
    }
}
