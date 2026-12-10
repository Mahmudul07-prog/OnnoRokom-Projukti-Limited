using Microsoft.AspNetCore.Mvc;
using StudentFeeLedger.Api.Contracts;
using StudentFeeLedger.Api.Infrastructure;
using StudentFeeLedger.Api.Services;

namespace StudentFeeLedger.Api.Endpoints;

public static class ApiEndpoints
{
    private const string IdempotencyHeader = "Idempotency-Key";

    public static void MapLedgerApi(this IEndpointRouteBuilder app)
    {
        // 1-2. Branches
        app.MapPost("/branches", async (CreateBranchRequest req, CatalogService svc, CancellationToken ct) =>
        {
            var branch = await svc.CreateBranchAsync(req, ct);
            return Results.Created($"/branches/{branch.Id}", branch);
        });
        app.MapGet("/branches", async (CatalogService svc, CancellationToken ct) => Results.Ok(await svc.GetBranchesAsync(ct)));

        // 3-5. Programs & courses
        app.MapPost("/programs", async (CreateProgramRequest req, CatalogService svc, CancellationToken ct) =>
        {
            var program = await svc.CreateProgramAsync(req, ct);
            return Results.Created($"/programs/{program.Id}", program);
        });
        app.MapGet("/programs", async (CatalogService svc, CancellationToken ct) => Results.Ok(await svc.GetProgramsAsync(ct)));
        app.MapPatch("/courses/{courseId:guid}", async (Guid courseId, UpdateCourseRequest req, CatalogService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateCourseFeeAsync(courseId, req, ct)));

        // 6-8. Students
        app.MapPost("/students", async (CreateStudentRequest req, [FromHeader(Name = IdempotencyHeader)] string? key,
            StudentService svc, CancellationToken ct) =>
        {
            var student = await svc.EnrolAsync(req, Validate.IdempotencyKey(key), ct);
            return Results.Created($"/students/{student.Id}", student);
        });
        app.MapGet("/students", async (string? q, Guid? branchId, Guid? programId, bool? hasDue, int? limit, int? offset,
            StudentService svc, HttpContext http, CancellationToken ct) =>
        {
            var page = await svc.ListAsync(q, branchId, programId, hasDue, limit, offset, ct);
            http.Response.Headers["X-Total-Count"] = page.Total.ToString();
            http.Response.Headers.AccessControlExposeHeaders = "X-Total-Count";
            return Results.Ok(page.Items);
        });
        app.MapGet("/students/{studentId:guid}", async (Guid studentId, StudentService svc, CancellationToken ct) =>
            await svc.GetAsync(studentId, ct) is { } student
                ? Results.Ok(student)
                : throw ApiException.NotFound("Student not found.", "STUDENT_NOT_FOUND"));

        // 9. Take payment
        app.MapPost("/students/{studentId:guid}/payments", async (Guid studentId, CreatePaymentRequest req,
            [FromHeader(Name = IdempotencyHeader)] string? key, PaymentService svc, CancellationToken ct) =>
        {
            var (payment, replayed) = await svc.TakePaymentAsync(studentId, req, Validate.IdempotencyKey(key), ct);
            return replayed ? Results.Ok(payment) : Results.Created($"/students/{studentId}", payment);
        });

        // 10. Reverse payment
        app.MapPost("/payments/{paymentId:guid}/reversal", async (Guid paymentId, ReversePaymentRequest req,
            [FromHeader(Name = IdempotencyHeader)] string? key, PaymentService svc, CancellationToken ct) =>
        {
            var (reversal, replayed) = await svc.ReverseAsync(paymentId, req, Validate.IdempotencyKey(key), ct);
            return replayed ? Results.Ok(reversal) : Results.Created($"/payments/{paymentId}/reversal", reversal);
        });

        // 11. Daily collection report
        app.MapGet("/branches/{branchId:guid}/collections", async (Guid branchId, string? date, ReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.CollectionsAsync(branchId, date, ct)));

        // Bonus: branch due report
        app.MapGet("/branches/{branchId:guid}/due-report", async (Guid branchId, ReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.DueReportAsync(branchId, ct)));
    }
}
