using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.DTOs.FeedbackDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Application.Validation;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class FeedbackService : IFeedbackService
    {
        private const int MinMessageLength = 5;
        private const int MaxMessageLength = 2000;
        private const int MaxNameLength = 60;
        private const int MaxEmailLength = 120;
        private const int MaxPageSize = 100;
        private const string AcceptedMessage = "Thanks, your feedback is in.";

        private readonly AppDbContext _context;
        private readonly FeedbackRateLimiter _rateLimiter;

        public FeedbackService(AppDbContext context, FeedbackRateLimiter rateLimiter)
        {
            _context = context;
            _rateLimiter = rateLimiter;
        }

        public async Task<FeedbackResponseDTO> CreateAsync(CreateFeedbackDTO createFeedbackDTO, string? ipAddress, string? userId)
        {
            // Honeypot first: a filled trap gets the exact answer a real message gets,
            // and nothing is written. Bots learn nothing from the reply.
            if (!string.IsNullOrWhiteSpace(createFeedbackDTO.Website))
                return new FeedbackResponseDTO { IsSuccess = true, Message = AcceptedMessage };

            var message = (createFeedbackDTO.Message ?? string.Empty).Trim();

            if (message.Length < MinMessageLength)
                return new FeedbackResponseDTO
                {
                    Message = $"Write at least {MinMessageLength} characters."
                };

            if (message.Length > MaxMessageLength)
                return new FeedbackResponseDTO
                {
                    Message = $"Keep it under {MaxMessageLength} characters."
                };

            var name = Shorten(createFeedbackDTO.Name, MaxNameLength);
            var email = Shorten(createFeedbackDTO.Email, MaxEmailLength);

            if (email is not null && !new EmailDomainAttribute().IsValid(email))
                return new FeedbackResponseDTO { Message = "That email address does not look right." };

            var key = string.IsNullOrWhiteSpace(ipAddress) ? "unknown" : ipAddress!;
            var limited = _rateLimiter.TryConsume(key);

            if (limited is not null)
                return new FeedbackResponseDTO { Message = limited, RateLimited = true };

            var feedback = new Feedback
            {
                Name = name,
                Email = email,
                Message = message,
                CreatedAt = DateTime.UtcNow,
                IpAddress = ipAddress,
                UserId = userId
            };

            _context.Feedbacks.Add(feedback);
            await _context.SaveChangesAsync();

            return new FeedbackResponseDTO { IsSuccess = true, Message = AcceptedMessage };
        }

        public async Task<FeedbackListResponseDTO> ListAsync(int page, int pageSize)
        {
            if (page < 1) page = 1;
            if (page > 100_000) page = 100_000;
            if (pageSize < 1) pageSize = 20;
            if (pageSize > MaxPageSize) pageSize = MaxPageSize;

            var query = _context.Feedbacks.AsNoTracking();

            int totalCount = await query.CountAsync();

            var items = await query
                .OrderByDescending(f => f.CreatedAt)
                .ThenByDescending(f => f.Id)
                .Skip((int)Math.Min(int.MaxValue, (long)(page - 1) * pageSize))
                .Take(pageSize)
                .Select(f => new FeedbackDTO
                {
                    Id = f.Id,
                    Name = f.Name,
                    Email = f.Email,
                    Message = f.Message,
                    CreatedAt = f.CreatedAt,
                    UserId = f.UserId
                })
                .ToListAsync();

            return new FeedbackListResponseDTO
            {
                IsSuccess = true,
                Items = items,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
            };
        }

        // Trims, turns blank into null, and caps the length the column allows.
        private static string? Shorten(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            var trimmed = value.Trim();
            return trimmed.Length > maxLength ? trimmed.Substring(0, maxLength) : trimmed;
        }
    }
}
