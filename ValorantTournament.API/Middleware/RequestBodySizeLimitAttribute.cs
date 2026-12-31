using Microsoft.AspNetCore.Http.Metadata;

namespace ValorantTournament.API.Middleware
{
    // Endpoint-metadata-only twin of [RequestSizeLimit]: routing reads
    // IRequestSizeLimitMetadata and applies it to Kestrel before any
    // middleware runs, which is all the chat and ticket screenshot
    // endpoints need. The MVC attribute additionally registers
    // RequestSizeLimitFilter, which tries to set the same limit again
    // after ChatImageBucketMiddleware has already read the body
    // prefix, finds the feature read-only, and logs a warning on
    // every such post. Endpoints whose body nobody reads before MVC
    // keep the plain [RequestSizeLimit].
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RequestBodySizeLimitAttribute : Attribute, IRequestSizeLimitMetadata
    {
        public RequestBodySizeLimitAttribute(long maxRequestBodySize)
        {
            MaxRequestBodySize = maxRequestBodySize;
        }

        public long? MaxRequestBodySize { get; }
    }
}
