using System.Text.Json.Serialization;

namespace ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs
{
    public class LoginResponseDTO
    {
        public string Id { get; set; }
        public string UserName { get; set; }
        public string Message { get; set; }
        public bool IsAuthenticated { get; set; } = false;
        public string Email { get; set; }
        public string Role { get; set; }

        // Session flags so an ordinary player does not pay for a managed-list
        // and an invites-list call on every sign-in just to learn both are
        // empty: the client only fetches those when these say there is
        // something to fetch (and on a throttled focus refresh for invites).
        public bool HasManagedTournaments { get; set; }
        public int PendingInvitesCount { get; set; }

        public string Token { get; set; }
        public DateTime ExpiresOn { get; set; }

        [JsonIgnore]
        public string? RefreshToken { get; set; }

        // Set when reuse of a revoked token was confirmed: the cookie the
        // caller presented is dead for good, so the controller deletes it
        // instead of leaving it to be presented again. Never serialized.
        [JsonIgnore]
        public bool ClearRefreshCookie { get; set; }
        public DateTime RefreshTokenExpiration { get; set; }
    }
}
