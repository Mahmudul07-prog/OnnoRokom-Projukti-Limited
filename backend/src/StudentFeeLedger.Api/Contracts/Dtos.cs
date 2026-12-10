using System.Text.Json.Serialization;

namespace StudentFeeLedger.Api.Contracts;

// ---------- Requests ----------
// Request properties are nullable on purpose: a missing field becomes a clear 400 message instead of a binder error.

public sealed record CreateBranchRequest(string? Name, string? Address);

public sealed record CreateCourseRequest(string? Name, decimal? Fee);

public sealed record CreateProgramRequest(string? Name, List<CreateCourseRequest>? Courses);

public sealed record UpdateCourseRequest(decimal? Fee);

public sealed record CreateStudentRequest(
    string? Name,
    string? Mobile,
    Guid? BranchId,
    Guid? ProgramId,
    List<Guid>? CourseIds,
    decimal? DiscountPercent);

/// <param name="ReceivedAt">Optional ISO-8601 instant WITH offset (e.g. 2026-12-05T14:30:00+06:00). Defaults to "now".</param>
public sealed record CreatePaymentRequest(Guid? BranchId, decimal? Amount, string? ReceivedAt);

public sealed record ReversePaymentRequest(string? Reason);

// ---------- Responses ----------

public sealed record BranchDto(Guid Id, int Code, string Name, string? Address, DateTime CreatedAt);

public sealed record CourseDto(Guid Id, string Name, long Fee);

public sealed record ProgramDto(Guid Id, string Name, IReadOnlyList<CourseDto> Courses);

public sealed record CourseFeeUpdatedDto(Guid Id, Guid ProgramId, string Name, long Fee);

public sealed record StudentCourseDto(Guid CourseId, string CourseName, long Fee, long Discount, long Payable);

public sealed record StudentSummaryDto(
    Guid Id,
    string Name,
    string Mobile,
    Guid BranchId,
    string BranchName,
    Guid ProgramId,
    string ProgramName,
    decimal DiscountPercent,
    long TotalFee,
    long TotalDiscount,
    long TotalPayable,
    long TotalPaid,
    long Due,
    DateTime EnrolledAt);

public sealed record ReversalInfoDto(Guid Id, string Reason, DateTime ReversedAt);

public sealed record PaymentDto(
    Guid Id,
    Guid StudentId,
    string ReceiptNumber,
    Guid BranchId,
    string BranchName,
    long Amount,
    DateTime ReceivedAt,
    DateTime CreatedAt,
    ReversalInfoDto? Reversal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? StudentDueAfter = null);

public sealed record StudentDetailDto(
    Guid Id,
    string Name,
    string Mobile,
    Guid BranchId,
    string BranchName,
    Guid ProgramId,
    string ProgramName,
    decimal DiscountPercent,
    long TotalFee,
    long TotalDiscount,
    long TotalPayable,
    long TotalPaid,
    long Due,
    DateTime EnrolledAt,
    IReadOnlyList<StudentCourseDto> Courses,
    IReadOnlyList<PaymentDto> Payments);

public sealed record ReversalDto(
    Guid Id,
    Guid PaymentId,
    Guid StudentId,
    string ReceiptNumber,
    Guid BranchId,
    long Amount,
    string Reason,
    DateTime ReversedAt,
    long StudentDueAfter);

public sealed record StudentPage(IReadOnlyList<StudentSummaryDto> Items, int Total);

public sealed record ReportPaymentDto(
    Guid PaymentId,
    string ReceiptNumber,
    Guid StudentId,
    string StudentName,
    string StudentMobile,
    long Amount,
    DateTime ReceivedAt);

public sealed record ReportReversalDto(
    Guid ReversalId,
    Guid PaymentId,
    string ReceiptNumber,
    Guid StudentId,
    string StudentName,
    long Amount,
    string Reason,
    DateTime ReversedAt);

public sealed record CollectionReportDto(
    Guid BranchId,
    string BranchName,
    string Date,
    string TimeZone,
    long TotalCollected,
    long TotalReversed,
    long NetCollection,
    int PaymentCount,
    int ReversalCount,
    IReadOnlyList<ReportPaymentDto> Payments,
    IReadOnlyList<ReportReversalDto> Reversals);

public sealed record ProgramDueDto(
    Guid ProgramId,
    string ProgramName,
    int StudentCount,
    long TotalPayable,
    long TotalPaid,
    long TotalDue);

public sealed record BranchDueReportDto(
    Guid BranchId,
    string BranchName,
    int StudentCount,
    long TotalPayable,
    long TotalPaid,
    long TotalDue,
    IReadOnlyList<ProgramDueDto> Programs);
