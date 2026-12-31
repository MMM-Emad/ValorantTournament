using Microsoft.AspNetCore.Http;

namespace ValorantTournament.Application.DTOs.ChatDTOs
{
    public class SendMatchMessageForm
    {
        public string? Body { get; set; }
        public IFormFile? Image { get; set; }

        // Null posts to the shared room; a team id posts to that team's
        // private admin chat. The server checks the caller belongs there.
        public int? TeamId { get; set; }
    }

    // A private admin chat the caller may open, named so the client can
    // label its tab without guessing which team is theirs.
    public class MatchChatChannelDTO
    {
        public int TeamId { get; set; }
        public string TeamName { get; set; } = null!;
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

        // Which room the message landed in: null is the shared room, a
        // team id is that team's private admin chat. Live pushes carry it
        // so the client files the message under the right tab.
        public int? TeamId { get; set; }
    }

    public class MatchChatResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<MatchMessageDTO> Messages { get; set; } = new();

        // True when older messages exist before the first one returned:
        // the client offers "load older" and pages with beforeId set to
        // the oldest id it holds.
        public bool HasMore { get; set; }

        // The private channels this caller may open (both teams for an
        // admin, their own team for a captain, none for anyone else).
        public List<MatchChatChannelDTO> Channels { get; set; } = new();
    }

    public class MatchMessageResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public MatchMessageDTO? Sent { get; set; }
    }
}