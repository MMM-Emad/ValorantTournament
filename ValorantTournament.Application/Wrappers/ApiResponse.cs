using System.Net;

namespace ValorantTournament.Application.Wrappers
{
    public class ApiResponse
    {
        public object Data { get; set; }
        public string Message { get; set; }
        public HttpStatusCode StatusCode { get; set; }
        public List<string> Errors { get; set; } = new();
        public bool Succeeded { get; set; }

        public static ApiResponse Success(object data, string message = "", HttpStatusCode statusCode = HttpStatusCode.OK)
            => new() { Succeeded = true, Data = data, Message = message, StatusCode = statusCode };

        public static ApiResponse Success(string message = "")
            => new() { Succeeded = true, Message = message, StatusCode = HttpStatusCode.OK };

        public static ApiResponse Created(string message = "")
            => new() { Succeeded = true, Message = message, StatusCode = HttpStatusCode.Created };

        public static ApiResponse Created(object data, string message = "")
            => new() { Succeeded = true, Data = data, Message = message, StatusCode = HttpStatusCode.Created };

        public static ApiResponse Updated(string message = "")
            => new() { Succeeded = true, Message = message, StatusCode = HttpStatusCode.OK };

        public static ApiResponse BadRequest(List<string> errors, HttpStatusCode statusCode = HttpStatusCode.BadRequest)
            => new() { Succeeded = false, Errors = errors, StatusCode = statusCode };

        public static ApiResponse NotFound(string message = "", HttpStatusCode statusCode = HttpStatusCode.NotFound)
            => new() { Succeeded = false, Message = message, StatusCode = statusCode };

        public static ApiResponse Unauthorized(List<string> errors, HttpStatusCode statusCode = HttpStatusCode.Unauthorized)
            => new() { Succeeded = false, Message = "", Errors = errors, StatusCode = statusCode };

        public static ApiResponse Forbidden(List<string> errors, HttpStatusCode statusCode = HttpStatusCode.Forbidden)
            => new() { Succeeded = false, Errors = errors, StatusCode = statusCode };

        public static ApiResponse Deleted(string message)
            => new() { Succeeded = true, Message = message, StatusCode = HttpStatusCode.NoContent };

        public static ApiResponse Conflict(List<string> errors, HttpStatusCode statusCode = HttpStatusCode.Conflict)
            => new() { Succeeded = false, Errors = errors, StatusCode = statusCode };
    }
}
