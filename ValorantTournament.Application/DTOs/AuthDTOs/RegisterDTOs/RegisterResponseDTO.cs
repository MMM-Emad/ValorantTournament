using System.Text.Json.Serialization;

namespace ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs
{
    public class RegisterResponseDTO
    {
        public string Message { get; set; }
        public string Email { get; set; }
        public string Role { get; set; }
        [JsonIgnore]
        public bool IsRegistered { get; set; } = false;
    }
}
