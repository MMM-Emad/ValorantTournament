namespace ValorantTournament.Application.DTOs.FeedbackDTOs
{
    // Posted from the public contact page. Message is validated in the service, after
    // the honeypot check, so a bot that fills the trap always gets the same answer.
    public class CreateFeedbackDTO
    {
        public string? Name { get; set; }

        public string? Email { get; set; }

        public string? Message { get; set; }

        // Honeypot: hidden in the form, so only a bot fills it in.
        public string? Website { get; set; }
    }

    public class FeedbackDTO
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string Message { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public string? UserId { get; set; }
    }

    public class FeedbackListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<FeedbackDTO> Items { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages { get; set; }
    }

    public class FeedbackResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;

        // True when the message was refused by the per-IP limit, so the controller can
        // answer 429 instead of 400.
        public bool RateLimited { get; set; }
    }
}
