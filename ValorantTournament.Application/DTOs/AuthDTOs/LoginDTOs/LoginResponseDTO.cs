using System.Text.Json.Serialization;

namespace ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs
{
    public class LoginResponseDTO
    {
        public string Id { get; set; }
        public string UserName { get; set; }
        public string Message { get; set; }
        public bool IsAuthenticated { get; set; } = false;
        public bool IsVerified { get; set; } = false;
        public string Email { get; set; }
        public string Role { get; set; }
        public string Token { get; set; }
        public DateTime ExpiresOn { get; set; }

        [JsonIgnore]
        public string? RefreshToken { get; set; }
        public DateTime RefreshTokenExpiration { get; set; }
    }
}
