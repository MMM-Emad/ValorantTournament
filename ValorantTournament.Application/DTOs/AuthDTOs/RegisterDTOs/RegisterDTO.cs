using System.ComponentModel.DataAnnotations;
using ValorantTournament.Application.Validation;

namespace ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs
{
    public class RegisterDTO
    {
        [Required]
        [MaxLength(50)]
        public string UserName { get; set; }

        [Required]
        [MaxLength(50)]
        public string DiscordId { get; set; }

        [Required]
        [MaxLength(22)]
        public string RiotId { get; set; }

        [Required]
        [EmailAddress]
        [EmailDomain]
        [MaxLength(256)]
        public string Email { get; set; }

        [Required]
        [MaxLength(128)]
        public string Password { get; set; }
    }
}
