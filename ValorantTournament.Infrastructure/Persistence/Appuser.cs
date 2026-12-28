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

        // NOT auto-included (AutoInclude(false) in AppUserConfiguration):
        // a plain user query leaves this empty even when rows exist, so
        // any code that reads or rewrites sessions must Include it (or
        // call AuthService.LoadRefreshTokensAsync) first. Touching it
        // unloaded fails silently — Clear() would delete nothing.
        public List<RefreshTokenModel> RefreshTokens { get; set; } = new();
    }
}
