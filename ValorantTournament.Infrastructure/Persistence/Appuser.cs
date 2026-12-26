using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Infrastructure.Persistence
{
    public class AppUser : IdentityUser
    {

        [Required, MaxLength(50)]
        public string DiscordId { get; set; }

        [Required, MaxLength(50)]
        public string RiotId { get; set; }

        public string Password { get; set; }

        public DateTime CreatedAt { get; set; }

        public List<RefreshTokenModel> RefreshTokens { get; set; } = new();
    }
}
