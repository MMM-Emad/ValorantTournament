using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    public class OTPService : IOTPService
    {
        private readonly IMemoryCache _cache;

        // The read-count-write in ValidateOtp has to be one step: without the lock,
        // concurrent guesses each read the same attempt count and all get through,
        // so the cap below was a suggestion under parallel guessing.
        // static: the service is registered scoped, so an instance field would give
        // every request its own lock and exclude nothing.
        private static readonly object _gate = new();
        private readonly TimeSpan _expirationTime = TimeSpan.FromMinutes(10);

        // A six-digit code has a million possibilities; without a per-code attempt cap
        // the only brake on guessing was the per-IP rate limiter, which a distributed
        // guess walks around. Five wrong tries burn the code.
        private const int MaxAttempts = 5;

        // Send budget per address: one code a minute, five an hour. Without it
        // one caller could drain the mail provider's daily quota through the
        // forgot-password endpoint and keep replacing a victim's code before
        // they could type it.
        private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
        private const int MaxSendsPerHour = 5;

        private sealed record SendBudget(List<DateTimeOffset> SentAt);

        private sealed record OtpEntry(string Code, int Attempts, DateTimeOffset ExpiresAt);

        public OTPService(IMemoryCache cache)
        {
            _cache = cache;
        }

        public string GenerateAndStoreOtp(string email)
        {
            TryGenerateAndStoreOtp(email, out var otpCode);
            return otpCode;
        }

        public bool TryGenerateAndStoreOtp(string email, out string otpCode)
        {
            lock (_gate)
            {
                var now = DateTimeOffset.UtcNow;
                var budgetKey = BudgetKey(email);
                _cache.TryGetValue(budgetKey, out SendBudget? budget);
                var sentAt = budget?.SentAt
                    .Where(t => t > now.AddHours(-1))
                    .ToList() ?? new List<DateTimeOffset>();

                if (sentAt.Count >= MaxSendsPerHour ||
                    (sentAt.Count > 0 && sentAt[^1] > now - ResendCooldown))
                {
                    // Refused: the code already in the player's inbox stays
                    // valid instead of being silently replaced.
                    otpCode = string.Empty;
                    return false;
                }

                otpCode = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
                var entry = new OtpEntry(otpCode, 0, now.Add(_expirationTime));
                _cache.Set(CacheKey(email), entry, _expirationTime);

                sentAt.Add(now);
                _cache.Set(budgetKey, new SendBudget(sentAt), TimeSpan.FromHours(1));
                return true;
            }
        }

        public void ReleaseOtp(string email)
        {
            lock (_gate)
            {
                _cache.Remove(CacheKey(email));

                // Drop the cooldown stamp so a failed send can be retried at
                // once; the hourly count keeps the failed attempt.
                var budgetKey = BudgetKey(email);
                if (_cache.TryGetValue(budgetKey, out SendBudget? budget) && budget is not null
                    && budget.SentAt.Count > 0)
                {
                    var sentAt = budget.SentAt.ToList();
                    sentAt[^1] = DateTimeOffset.UtcNow - ResendCooldown;
                    _cache.Set(budgetKey, new SendBudget(sentAt), TimeSpan.FromHours(1));
                }
            }
        }

        public bool ValidateOtp(string email, string providedOtp)
        {
            lock (_gate)
            {
                return ValidateOtpLocked(email, providedOtp);
            }
        }

        private bool ValidateOtpLocked(string email, string providedOtp)
        {
            var cacheKey = CacheKey(email);
            if (!_cache.TryGetValue(cacheKey, out OtpEntry? entry) || entry is null)
                return false;

            var matches = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(entry.Code),
                Encoding.UTF8.GetBytes(providedOtp ?? string.Empty));

            if (matches)
            {
                _cache.Remove(cacheKey);
                return true;
            }

            var attempts = entry.Attempts + 1;
            if (attempts >= MaxAttempts)
            {
                _cache.Remove(cacheKey);
            }
            else
            {
                // Keep the original expiry: a wrong guess must not extend the code's life.
                var remaining = entry.ExpiresAt - DateTimeOffset.UtcNow;
                if (remaining > TimeSpan.Zero)
                    _cache.Set(cacheKey, entry with { Attempts = attempts }, remaining);
            }

            return false;
        }

        private static string CacheKey(string email) => $"OTP_{email.ToLowerInvariant()}";

        private static string BudgetKey(string email) => $"OTP_SENDS_{email.ToLowerInvariant()}";
    }
}
