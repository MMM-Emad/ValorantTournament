using System.Buffers;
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
    // the body so model binding sees it untouched. Register is
    // untouched.
    //
    // Anything it cannot extract an email from is bucketed under one
    // shared "unparsed" key per IP instead of falling back to the
    // IP-only budget: model binding accepts bodies this scan cannot
    // parse -- a UTF-8 BOM, or UTF-16 with charset=utf-16, which the
    // JSON input formatter transcodes -- so the old IP-only fallback
    // was a 15x bypass of the account bucket for anyone who encoded
    // the same login differently. A body with no usable email cannot
    // authenticate anyway, so sharing the tight bucket costs a real
    // player nothing; the real client always sends plain UTF-8.
    public class LoginAccountBucketMiddleware
    {
        public const string AccountKeyItem = "login-account-bucket-key";

        private const string UnparsedKey = "unparsed";

        // A login body is two short fields (email <= 256, password
        // <= 128 characters); even fully \uXXXX-escaped it stays
        // well under 4 KB. Reading is capped there, in memory, so
        // this pre-limiter step cannot be made to buffer -- or, past
        // the old 30 KB buffering threshold, spool to a temp file --
        // a huge body. A body that fills the cap is bucketed as
        // unparsed rather than skipping the account bucket by
        // padding the email past the scan.
        private const int MaxBodyBytes = 4 * 1024;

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
            // Default first: every exit that does not find an email
            // leaves the shared unparsed bucket in place.
            context.Items[AccountKeyItem] = UnparsedKey;
            request.EnableBuffering(MaxBodyBytes);

            var rented = ArrayPool<byte>.Shared.Rent(MaxBodyBytes);
            try
            {
                var scanned = 0;
                int read;
                while (scanned < MaxBodyBytes
                       && (read = await request.Body.ReadAsync(
                               rented.AsMemory(scanned, MaxBodyBytes - scanned),
                               context.RequestAborted)) > 0)
                {
                    scanned += read;
                }

                // Empty, or filled the cap (oversized, or exactly at
                // it): unparsed either way. A complete login body
                // that large is not one the real client sends, and
                // it still logs in under the shared bucket.
                if (scanned == 0 || scanned == MaxBodyBytes)
                    return;

                using var document = JsonDocument.Parse(
                    rented.AsMemory(0, scanned));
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
                // Malformed (or BOM/UTF-16) body: the shared unparsed
                // bucket set above, not the IP-only budget.
            }
            finally
            {
                request.Body.Position = 0;
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }
}
