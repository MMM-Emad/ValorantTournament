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

        private sealed record OtpEntry(string Code, int Attempts, DateTimeOffset ExpiresAt);

        public OTPService(IMemoryCache cache)
        {
            _cache = cache;
        }

        public string GenerateAndStoreOtp(string email)
        {
            var otpCode = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            var entry = new OtpEntry(otpCode, 0, DateTimeOffset.UtcNow.Add(_expirationTime));
            lock (_gate)
            {
                _cache.Set(CacheKey(email), entry, _expirationTime);
            }
            return otpCode;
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
    }
}
