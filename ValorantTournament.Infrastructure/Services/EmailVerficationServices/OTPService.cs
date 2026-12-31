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

        // Failed sends are refunded against the five above (see
        // ReleaseOtp), so attempts as a whole need their own ceiling:
        // without it an address whose mail always fails could be used to
        // hammer the provider for an hour, bounded only by the per-IP
        // rate limiter. Fifteen leaves room for a flaky provider and a
        // few retries after it recovers.
        private const int MaxAttemptsPerHour = 15;

        private sealed record SendStamp(DateTimeOffset At, bool Failed);

        private sealed record SendBudget(List<SendStamp> SentAt);

        private sealed record OtpEntry(string Code, int Attempts, DateTimeOffset ExpiresAt);

        public OTPService(IMemoryCache cache)
        {
            _cache = cache;
        }

        public bool TryGenerateAndStoreOtp(string email, out string otpCode)
        {
            lock (_gate)
            {
                var now = DateTimeOffset.UtcNow;
                var budgetKey = BudgetKey(email);
                _cache.TryGetValue(budgetKey, out SendBudget? budget);
                var sentAt = budget?.SentAt
                    .Where(t => t.At > now.AddHours(-1))
                    .ToList() ?? new List<SendStamp>();
                var delivered = sentAt.Where(t => !t.Failed).ToList();

                if (delivered.Count >= MaxSendsPerHour ||
                    sentAt.Count >= MaxAttemptsPerHour ||
                    (delivered.Count > 0 && delivered[^1].At > now - ResendCooldown))
                {
                    // Refused: the code already in the player's inbox stays
                    // valid instead of being silently replaced.
                    otpCode = string.Empty;
                    return false;
                }

                otpCode = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
                var entry = new OtpEntry(otpCode, 0, now.Add(_expirationTime));
                _cache.Set(CacheKey(email), entry, _expirationTime);

                sentAt.Add(new SendStamp(now, Failed: false));
                _cache.Set(budgetKey, new SendBudget(sentAt), TimeSpan.FromHours(1));
                return true;
            }
        }

        public void ReleaseOtp(string email, string otpCode)
        {
            lock (_gate)
            {
                // Only the code that failed is released. A send slow enough
                // to outlive the cooldown can be replaced by a newer code;
                // releasing by address alone would delete that live code
                // and refund the wrong stamp.
                if (!_cache.TryGetValue(CacheKey(email), out OtpEntry? entry)
                    || entry is null
                    || !string.Equals(entry.Code, otpCode, StringComparison.Ordinal))
                    return;

                _cache.Remove(CacheKey(email));

                // Refund the stamp, do not just age it past the cooldown:
                // ageing kept the failed attempt in the five-an-hour
                // count, so five provider failures locked the player out
                // for the hour with no code ever delivered — the same
                // lockout the email-change budget already refunds. The
                // stamp stays in the list as a failed attempt, which is
                // what MaxAttemptsPerHour counts.
                var budgetKey = BudgetKey(email);
                if (_cache.TryGetValue(budgetKey, out SendBudget? budget) && budget is not null)
                {
                    var sentAt = budget.SentAt.ToList();
                    for (var i = sentAt.Count - 1; i >= 0; i--)
                    {
                        if (!sentAt[i].Failed)
                        {
                            sentAt[i] = sentAt[i] with { Failed = true };
                            break;
                        }
                    }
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
