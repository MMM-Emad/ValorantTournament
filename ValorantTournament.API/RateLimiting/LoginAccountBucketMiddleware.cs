using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ValorantTournament.API.RateLimiting
{
    // The auth-entry budget is 150/min per IP so a cafe can sign in, but
    // that also gives credential stuffing 150 guesses a minute spread
    // over many accounts. Login therefore carries a second, tighter
    // bucket per (account, IP) — see ApiRateLimiting — which needs the
    // email from the request body before the rate limiter runs. This
    // middleware reads just that field for POST /api/auth/login, stashes
    // a hash of the normalized address in HttpContext.Items, and rewinds
    // the body so model binding sees it untouched. Anything it cannot
    // parse falls back to the IP-only bucket; model binding will refuse
    // the malformed body anyway. Register is untouched.
    public class LoginAccountBucketMiddleware
    {
        public const string AccountKeyItem = "login-account-bucket-key";

        // A login body is two short fields. Reading is capped so this
        // pre-limiter step cannot be made to buffer a huge body; an
        // oversized body still gets bucketed, under one shared key per
        // IP, rather than skipping the account bucket by padding.
        private const int MaxBodyBytes = 64 * 1024;

        private readonly RequestDelegate _next;

        public LoginAccountBucketMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (HttpMethods.IsPost(context.Request.Method)
                && string.Equals(
                    (context.Request.Path.Value ?? string.Empty).TrimEnd('/'),
                    "/api/auth/login",
                    StringComparison.OrdinalIgnoreCase))
            {
                await CaptureAccountKeyAsync(context);
            }

            await _next(context);
        }

        private static async Task CaptureAccountKeyAsync(HttpContext context)
        {
            var request = context.Request;
            request.EnableBuffering();

            try
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[8192];
                int read;
                while ((read = await request.Body.ReadAsync(
                           chunk, context.RequestAborted)) > 0)
                {
                    if (buffer.Length + read > MaxBodyBytes)
                    {
                        context.Items[AccountKeyItem] = "oversized";
                        return;
                    }

                    buffer.Write(chunk, 0, read);
                }

                if (buffer.Length == 0)
                    return;

                using var document = JsonDocument.Parse(buffer.ToArray());
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    return;

                // Keep scanning to the last email property: with a
                // duplicated field, model binding (System.Text.Json)
                // binds the last occurrence, so keying the bucket on
                // the first would let a decoy first email — rotating,
                // or simply empty — spend a partition that is never
                // authenticated against while the real address in the
                // second field guesses under the IP budget alone.
                string? email = null;
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!string.Equals(property.Name, "email", StringComparison.OrdinalIgnoreCase)
                        || property.Value.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    email = property.Value.GetString()?.Trim().ToLowerInvariant();
                }

                if (!string.IsNullOrEmpty(email))
                {
                    // Hashed: the limiter keeps partition keys in a
                    // dictionary, and raw addresses need not sit there.
                    context.Items[AccountKeyItem] = Convert.ToHexString(
                        SHA256.HashData(Encoding.UTF8.GetBytes(email)));
                }
            }
            catch (JsonException)
            {
                // Malformed body: IP-only bucket, model binding refuses it.
            }
            finally
            {
                request.Body.Position = 0;
            }
        }
    }
}
