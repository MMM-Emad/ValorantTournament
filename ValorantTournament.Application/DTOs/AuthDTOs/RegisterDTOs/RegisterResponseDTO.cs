using System.Text.Json.Serialization;

namespace ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs
{
    public class RegisterResponseDTO
    {
        public string Message { get; set; }
        public string Id { get; set; }
        public string UserName { get; set; }
        public string Email { get; set; }
        public string Role { get; set; }
        public bool IsAuthenticated { get; set; } = false;
        public string Token { get; set; }
        public DateTime ExpiresOn { get; set; }

        [JsonIgnore]
        public string? RefreshToken { get; set; }
        public DateTime RefreshTokenExpiration { get; set; }

        [JsonIgnore]
        public bool IsRegistered { get; set; } = false;
    }
}
