using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs
{
    public class RegisterDTO
    {
        [Required]
        [MaxLength(50)]
        public string UserName { get; set; }

        [Required]
        [MaxLength(11)]
        [MinLength(11)]
        public string PhoneNumber { get; set; }

        [Required]
        [MaxLength(50)]
        public string DiscordId { get; set; }

        [Required]
        [MaxLength(50)]
        public string RiotId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Email { get; set; }

        [Required]
        public string Password { get; set; }
    }
}
