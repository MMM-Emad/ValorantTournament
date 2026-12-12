using Microsoft.AspNetCore.Http;

namespace ValorantTournament.Application.DTOs.ChatDTOs
{
    public class SendMatchMessageForm
    {
        public string? Body { get; set; }
        public IFormFile? Image { get; set; }
    }

    public class MatchMessageDTO
    {
        public int Id { get; set; }
        public string SenderUserId { get; set; } = null!;
        public string SenderName { get; set; } = null!;
        public string Type { get; set; } = null!;
        public string? Body { get; set; }
        public string? ImageUrl { get; set; }
        public DateTime SentAt { get; set; }
    }

    public class MatchChatResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<MatchMessageDTO> Messages { get; set; } = new();
    }

    public class MatchMessageResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public MatchMessageDTO? Sent { get; set; }
    }
}