using System.Buffers;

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
    // false positive (the pattern inside a message body) only spends
    // the sender's own tighter bucket.
    //
    // The scan runs before the rate limiter, so it must be cheap and
    // it must not run for callers who cannot upload at all: the chat
    // and ticket endpoints are [Authorize], and an anonymous post
    // there is a 401 that never reaches Cloudinary, so scanning it
    // only burned CPU ahead of the 401/429. Guest ticket posts are
    // the exception -- anonymous by design, and their screenshots
    // count against the per-IP image bucket -- so those are always
    // scanned. The scan itself walks the raw bytes: the string
    // version it replaces (decode + ToLowerInvariant + three
    // Replace passes over 64 KB) allocated several large-object-heap
    // strings per request.
    public class ChatImageBucketMiddleware
    {
        public const string HasImageItem = "has-image";

        private const int MaxScanBytes = 64 * 1024;

        private enum UploadPath
        {
            None,
            // [Authorize] endpoints: only scan signed-in callers.
            Authenticated,
            // Guest ticket endpoints: anonymous, always scan.
            Guest
        }

        private readonly RequestDelegate _next;

        public ChatImageBucketMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (HttpMethods.IsPost(context.Request.Method)
                && (context.Request.ContentType ?? string.Empty)
                    .StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            {
                var path = ClassifyPath(context.Request.Path.Value);
                if (path == UploadPath.Guest
                    || (path == UploadPath.Authenticated
                        && context.User.Identity?.IsAuthenticated == true))
                {
                    await CaptureHasImageAsync(context);
                }
            }

            await _next(context);
        }

        // The multipart posts that can carry a screenshot:
        // /api/match/{matchId}/chat, ticket create/reply, and guest
        // ticket create/reply. Nothing else is scanned.
        private static UploadPath ClassifyPath(string? path)
        {
            var segments = (path ?? string.Empty)
                .TrimEnd('/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2
                || !string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase))
                return UploadPath.None;

            if (string.Equals(segments[1], "match", StringComparison.OrdinalIgnoreCase))
                return segments.Length == 4
                    && int.TryParse(segments[2], out _)
                    && string.Equals(segments[3], "chat", StringComparison.OrdinalIgnoreCase)
                    ? UploadPath.Authenticated
                    : UploadPath.None;

            if (!string.Equals(segments[1], "tickets", StringComparison.OrdinalIgnoreCase))
                return UploadPath.None;

            if (segments.Length == 2
                || (segments.Length == 4
                    && int.TryParse(segments[2], out _)
                    && string.Equals(segments[3], "reply", StringComparison.OrdinalIgnoreCase)))
                return UploadPath.Authenticated;

            if ((segments.Length == 3
                    && string.Equals(segments[2], "guest", StringComparison.OrdinalIgnoreCase))
                || (segments.Length == 4
                    && string.Equals(segments[2], "guest", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(segments[3], "reply", StringComparison.OrdinalIgnoreCase)))
                return UploadPath.Guest;

            return UploadPath.None;
        }

        private static async Task CaptureHasImageAsync(HttpContext context)
        {
            var request = context.Request;
            // Buffer so model binding re-reads the scanned prefix. The
            // threshold keeps the scan in memory; a full screenshot
            // still spools to disk past it, as the form parser would.
            request.EnableBuffering(MaxScanBytes * 2);

            var rented = ArrayPool<byte>.Shared.Rent(MaxScanBytes);
            try
            {
                var scanned = 0;
                int read;
                while (scanned < MaxScanBytes
                       && (read = await request.Body.ReadAsync(
                               rented.AsMemory(scanned, MaxScanBytes - scanned),
                               context.RequestAborted)) > 0)
                {
                    scanned += read;
                }

                var hasImage = HasImagePart(rented.AsSpan(0, scanned));

                // More body past the scan with no image header seen yet:
                // count it as an image (see class comment). One extra
                // byte answers that without reading the upload.
                if (!hasImage && scanned == MaxScanBytes)
                {
                    hasImage = await request.Body.ReadAsync(
                        rented.AsMemory(0, 1), context.RequestAborted) > 0;
                }

                if (hasImage)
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
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        // Part headers are ASCII, so the scan matches bytes directly.
        // A part only binds to the DTO's IFormFile Image property if
        // it carries a filename (filename= or the RFC 5987
        // filename*= form, which model binding also accepts), so any
        // filename parameter counts, whatever the field is named.
        // The image field name counts too, in every shape binding
        // accepts: name="image", name=image, name = "image" with
        // spaces or tabs around the '=', any casing, and the
        // prefixed name="form.image" (the [FromForm] parameter is
        // called form, and binding resolves the dotted name to the
        // same property -- matching only name=image let that shape
        // post screenshots under the 50/min text budget). Matching
        // a shape binding would refuse only spends the sender's own
        // tighter bucket.
        private static bool HasImagePart(ReadOnlySpan<byte> scanned)
        {
            for (var i = 0; i < scanned.Length; i++)
            {
                var b = scanned[i];
                if (b is not ((byte)'f' or (byte)'F' or (byte)'n' or (byte)'N'))
                    continue;

                // A parameter starts after ';' (or the header colon /
                // whitespace); without this, a body field called
                // username= would read as name=.
                if (i > 0 && scanned[i - 1] is not ((byte)';' or (byte)':'
                        or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
                    continue;

                if (MatchesKeyword(scanned, i, "filename"))
                {
                    if (ParameterValueStart(scanned, i + "filename".Length) >= 0)
                        return true;
                }
                else if (MatchesKeyword(scanned, i, "name"))
                {
                    var valueStart = ParameterValueStart(scanned, i + "name".Length);
                    if (valueStart >= 0 && IsImageFieldValue(scanned, valueStart))
                        return true;
                }
            }

            return false;
        }

        private static bool MatchesKeyword(
            ReadOnlySpan<byte> scanned, int start, string keyword)
        {
            if (start + keyword.Length > scanned.Length)
                return false;
            for (var i = 0; i < keyword.Length; i++)
            {
                // ASCII case fold; keyword is lowercase letters only.
                if ((scanned[start + i] | 0x20) != keyword[i])
                    return false;
            }
            return true;
        }

        // From just past a parameter name to the first value byte:
        // an optional '*' (filename*=UTF-8''a.png), spaces/tabs, '=',
        // spaces/tabs, and an opening quote are all skipped. Returns
        // -1 when the shape is not name=value at all.
        private static int ParameterValueStart(ReadOnlySpan<byte> scanned, int pos)
        {
            if (pos < scanned.Length && scanned[pos] == (byte)'*')
                pos++;
            while (pos < scanned.Length
                   && scanned[pos] is ((byte)' ' or (byte)'\t'))
                pos++;
            if (pos >= scanned.Length || scanned[pos] != (byte)'=')
                return -1;
            pos++;
            while (pos < scanned.Length
                   && scanned[pos] is ((byte)' ' or (byte)'\t'))
                pos++;
            if (pos < scanned.Length && scanned[pos] == (byte)'"')
                pos++;
            return pos;
        }

        private static bool IsImageFieldValue(ReadOnlySpan<byte> scanned, int start)
        {
            var end = start;
            while (end < scanned.Length
                   && scanned[end] is not ((byte)'"' or (byte)';' or (byte)' '
                       or (byte)'\t' or (byte)'\r' or (byte)'\n'))
                end++;

            var value = scanned[start..end];
            return EqualsIgnoreCase(value, "image")
                || EndsWithIgnoreCase(value, ".image")
                || EndsWithIgnoreCase(value, "[image]")
                || EndsWithIgnoreCase(value, "''image");
        }

        private static bool EqualsIgnoreCase(ReadOnlySpan<byte> value, string text)
        {
            if (value.Length != text.Length)
                return false;
            for (var i = 0; i < text.Length; i++)
            {
                // ASCII case fold on letters only; the suffixes carry
                // punctuation a blanket | 0x20 would mangle.
                var b = value[i];
                if (b is >= (byte)'A' and <= (byte)'Z')
                    b = (byte)(b + ('a' - 'A'));
                if (b != text[i])
                    return false;
            }
            return true;
        }

        private static bool EndsWithIgnoreCase(ReadOnlySpan<byte> value, string suffix) =>
            value.Length > suffix.Length
            && EqualsIgnoreCase(value[^suffix.Length..], suffix);
    }
}
