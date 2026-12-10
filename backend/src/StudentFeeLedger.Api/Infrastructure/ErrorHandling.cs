using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace StudentFeeLedger.Api.Infrastructure;

/// <summary>Turns every failure into a consistent application/problem+json body with a human-readable "detail".</summary>
public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (status, code, title, detail) = Map(ex);

        if (status >= 500)
            logger.LogError(ex, "Unhandled error on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
        else
            logger.LogInformation("{Method} {Path} -> {Status} {Code}: {Detail}", ctx.Request.Method, ctx.Request.Path, status, code, detail);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Type = $"https://httpstatuses.io/{status}",
            Instance = ctx.Request.Path
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = ctx.TraceIdentifier;
        if (ex is ApiException { Extensions: { } extras })
            foreach (var (key, value) in extras) problem.Extensions[key] = value;

        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(problem, ProblemJson.Options), ct);
        return true;
    }

    private static (int Status, string Code, string Title, string Detail) Map(Exception ex) => ex switch
    {
        ApiException api => (api.Status, api.Code, TitleFor(api.Status), api.Message),

        BadHttpRequestException or JsonException =>
            (400, "MALFORMED_REQUEST", "Bad request",
             "The request body could not be understood. Check that every field has the right type " +
             "(for example: amounts are whole numbers and ids are valid GUIDs)."),

        PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable } or
        PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected } or
        PostgresException { SqlState: PostgresErrorCodes.SerializationFailure } =>
            (503, "TEMPORARILY_BUSY", "Service busy",
             "The system is busy with another operation on the same record. Nothing was saved - please try again."),

        NpgsqlException { InnerException: System.Net.Sockets.SocketException } or
        TimeoutException or
        NpgsqlException { IsTransient: true } =>
            (503, "DATABASE_UNAVAILABLE", "Database unavailable",
             "The database is not reachable right now. Nothing was saved - please try again in a moment."),

        _ => (500, "INTERNAL_ERROR", "Server error",
              "Something went wrong on the server. Nothing was saved. Please try again; if it keeps happening, contact support.")
    };

    private static string TitleFor(int status) => status switch
    {
        400 => "Invalid request",
        404 => "Not found",
        409 => "Conflict",
        422 => "Rule violation",
        _ => "Error"
    };
}

internal static class ProblemJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}
