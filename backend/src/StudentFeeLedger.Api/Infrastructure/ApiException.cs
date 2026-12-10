namespace StudentFeeLedger.Api.Infrastructure;

/// <summary>An expected, user-facing failure. Mapped to an RFC 7807 problem response.</summary>
public sealed class ApiException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    /// <summary>Machine-readable extras (for example the current due) so clients can build their own message.</summary>
    public IDictionary<string, object?>? Extensions { get; init; }

    public static ApiException BadRequest(string message, string code = "VALIDATION_ERROR") => new(400, code, message);
    public static ApiException NotFound(string message, string code = "NOT_FOUND") => new(404, code, message);
    public static ApiException Conflict(string message, string code) => new(409, code, message);
    public static ApiException Unprocessable(string message, string code) => new(422, code, message);
}
