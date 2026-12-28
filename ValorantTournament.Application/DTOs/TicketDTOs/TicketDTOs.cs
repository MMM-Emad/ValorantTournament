using Microsoft.AspNetCore.Http;

namespace ValorantTournament.Application.DTOs.TicketDTOs
{
    // Multipart forms, like match chat: every message may carry a screenshot.
    public class CreateTicketForm
    {
        public string? Title { get; set; }
        public string? Category { get; set; }
        public int? TournamentId { get; set; }
        public string? Body { get; set; }
        public IFormFile? Image { get; set; }
    }

    public class ReplyTicketForm
    {
        public string? Body { get; set; }
        public IFormFile? Image { get; set; }
    }

    // A guest has no account to scope by: name and email are the identity,
    // the emailed secret link is the credential. Website is the honeypot,
    // same trap as feedback.
    public class CreateGuestTicketForm
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? Title { get; set; }
        public string? Body { get; set; }
        public IFormFile? Image { get; set; }
        public string? Website { get; set; }
    }

    public class ResendGuestLinkForm
    {
        public string? Email { get; set; }
        public string? Website { get; set; }
    }

    public class TicketMessageDTO
    {
        public int Id { get; set; }
        public string SenderUserId { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public bool FromAdmin { get; set; }
        public string? Body { get; set; }
        public string? ImageUrl { get; set; }
        public DateTime SentAt { get; set; }
    }

    public class TicketDTO
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int? TournamentId { get; set; }
        public string? TournamentName { get; set; }
        public string? UserId { get; set; }
        public string UserName { get; set; } = string.Empty;
        public bool IsGuest { get; set; }
        public string? GuestEmail { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime LastMessageAt { get; set; }
        public DateTime? ClosedAt { get; set; }
        public bool UnreadForAdmin { get; set; }
        public bool UnreadForUser { get; set; }
        public int MessageCount { get; set; }
        public List<TicketMessageDTO> Messages { get; set; } = new();
    }

    // The admin list row: no thread, just what the list shows.
    public class TicketListItemDTO
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int? TournamentId { get; set; }
        public string? TournamentName { get; set; }
        public string UserName { get; set; } = string.Empty;
        public bool IsGuest { get; set; }
        public string? GuestEmail { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime LastMessageAt { get; set; }
        public bool UnreadForAdmin { get; set; }
        public int MessageCount { get; set; }
    }

    public class TicketResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;

        // The ticket does not exist, or not for this caller: one generic
        // answer either way, so ids cannot be probed.
        public bool NotFound { get; set; }

        // A guest ticket that just closed was deleted outright; Ticket
        // carries the last snapshot so the client can say so.
        public bool Deleted { get; set; }

        public TicketDTO? Ticket { get; set; }
    }

    public class MyTicketResponseDTO
    {
        public bool IsSuccess { get; set; } = true;
        public string Message { get; set; } = string.Empty;
        public TicketDTO? Open { get; set; }
        public TicketDTO? LatestClosed { get; set; }
    }

    public class TicketListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<TicketListItemDTO> Items { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages { get; set; }
        public int OpenCount { get; set; }
    }

    public class TicketCountDTO
    {
        public int OpenCount { get; set; }
    }
}
