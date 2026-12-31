using System.Text;

namespace ValorantTournament.API.RateLimiting
{
    // Every screenshot upload is a Cloudinary upload and text is not,
    // so image posts carry extra budgets (see ApiRateLimiting): chat
    // screenshots 10 a minute per player, and all image uploads --
    // chat and support tickets together -- 40 an hour per IP, so
    // throwaway accounts behind one address cannot multiply the
    // per-account caps into a quota drain. The rate limiter runs
    // before model binding, so it cannot see whether the multipart
    // form carries an image; this middleware answers that one
    // question first and stashes it in HttpContext.Items, the same
    // shape as LoginAccountBucketMiddleware.
    //
    // It scans only the first 64 KB for the image part's header. The
    // real client sends the (<= 2,000 character) body first, then the
    // image, so the header lands well inside the scan. A form whose
    // image header is not found within the scan but which keeps going
    // past it is counted as an image anyway: padding a huge text part
    // in front of the image must not buy the text-only budget, and a
    // text body that large is refused by validation regardless. A
    // false positive (the word pattern inside a message body) only
    // spends the sender's own tighter bucket.
    public class ChatImageBucketMiddleware
    {
        public const string HasImageItem = "has-image";

        private const int MaxScanBytes = 64 * 1024;

        private readonly RequestDelegate _next;

        public ChatImageBucketMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (HttpMethods.IsPost(context.Request.Method)
                && IsImageUploadPath(context.Request.Path.Value)
                && (context.Request.ContentType ?? string.Empty)
                    .StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            {
                await CaptureHasImageAsync(context);
            }

            await _next(context);
        }

        // The multipart posts that can carry a screenshot:
        // /api/match/{matchId}/chat, ticket create/reply, and guest
        // ticket create/reply. Nothing else is scanned.
        private static bool IsImageUploadPath(string? path)
        {
            var segments = (path ?? string.Empty)
                .TrimEnd('/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2
                || !string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.Equals(segments[1], "match", StringComparison.OrdinalIgnoreCase))
                return segments.Length == 4
                    && int.TryParse(segments[2], out _)
                    && string.Equals(segments[3], "chat", StringComparison.OrdinalIgnoreCase);

            if (!string.Equals(segments[1], "tickets", StringComparison.OrdinalIgnoreCase))
                return false;

            return segments.Length == 2
                || (segments.Length == 3
                    && string.Equals(segments[2], "guest", StringComparison.OrdinalIgnoreCase))
                || (segments.Length == 4
                    && string.Equals(segments[2], "guest", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(segments[3], "reply", StringComparison.OrdinalIgnoreCase))
                || (segments.Length == 4
                    && int.TryParse(segments[2], out _)
                    && string.Equals(segments[3], "reply", StringComparison.OrdinalIgnoreCase));
        }

        private static async Task CaptureHasImageAsync(HttpContext context)
        {
            var request = context.Request;
            // Buffer so model binding re-reads the scanned prefix. The
            // threshold keeps the scan in memory; a full screenshot
            // still spools to disk past it, as the form parser would.
            request.EnableBuffering(MaxScanBytes * 2);

            try
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[8192];
                int read;
                while (buffer.Length < MaxScanBytes
                       && (read = await request.Body.ReadAsync(
                               chunk.AsMemory(0, Math.Min(
                                   chunk.Length,
                                   MaxScanBytes - (int)buffer.Length)),
                               context.RequestAborted)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                }

                // More body past the scan with no image header seen yet:
                // count it as an image (see class comment). One extra
                // byte answers that without reading the upload.
                var hasMore = buffer.Length == MaxScanBytes
                    && await request.Body.ReadAsync(
                           chunk.AsMemory(0, 1), context.RequestAborted) > 0;

                if (hasMore || HasImagePart(buffer.ToArray()))
                    context.Items[HasImageItem] = true;
            }
            catch (OperationCanceledException)
            {
                // Client went away mid-scan; the limiter and binding
                // will see the same aborted request.
            }
            finally
            {
                request.Body.Position = 0;
            }
        }

        private static bool HasImagePart(byte[] scanned)
        {
            // Part headers are ASCII; decoding lossily is fine because
            // only the header pattern is matched, never the content.
            // Quotes and spaces are stripped so name="image", name=image
            // and name = "image" all match the one pattern model
            // binding would accept.
            var text = Encoding.ASCII.GetString(scanned)
                .ToLowerInvariant()
                .Replace("\"", string.Empty)
                .Replace("'", string.Empty)
                .Replace(" ", string.Empty);
            return text.Contains("name=image");
        }
    }
}
