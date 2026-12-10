using Dapper;
using Npgsql;
using StudentFeeLedger.Api.Contracts;
using StudentFeeLedger.Api.Domain;
using StudentFeeLedger.Api.Infrastructure;

namespace StudentFeeLedger.Api.Services;

public sealed class ReportService(NpgsqlDataSource ds)
{
    /// <summary>
    /// Daily collection report for one branch and one Bangladesh calendar day.
    ///  - a payment counts on the day of its receivedAt, in the branch that took it;
    ///  - a reversal counts on the day it was made, in the branch of the ORIGINAL payment.
    /// Neither rule looks at later events, so reversing an old payment never rewrites an earlier day's report.
    /// </summary>
    public async Task<CollectionReportDto> CollectionsAsync(Guid branchId, string? date, CancellationToken ct)
    {
        DateOnly day;
        if (string.IsNullOrWhiteSpace(date)) day = BangladeshTime.Today();
        else if (!BangladeshTime.TryParseDate(date.Trim(), out day))
            throw ApiException.BadRequest("Date must look like YYYY-MM-DD, for example 2026-12-05.");

        await using var conn = await ds.OpenConnectionAsync(ct);
        var branchName = await conn.QuerySingleOrDefaultAsync<string>("SELECT name FROM branches WHERE id = @branchId", new { branchId });
        if (branchName is null) throw ApiException.NotFound("Branch not found.", "BRANCH_NOT_FOUND");

        var (startUtc, endUtc) = BangladeshTime.DayRangeUtc(day);

        var payments = (await conn.QueryAsync<PaymentLine>(
            """
            SELECT p.id AS payment_id, p.receipt_number, s.id AS student_id, s.name AS student_name, s.mobile AS student_mobile,
                   p.amount, p.received_at
            FROM payments p
            JOIN students s ON s.id = p.student_id
            WHERE p.branch_id = @branchId AND p.received_at >= @startUtc AND p.received_at < @endUtc
            ORDER BY p.received_at, p.receipt_number
            """, new { branchId, startUtc, endUtc }))
            .Select(r => new ReportPaymentDto(r.PaymentId, r.ReceiptNumber, r.StudentId, r.StudentName, r.StudentMobile, r.Amount,
                DateTime.SpecifyKind(r.ReceivedAt, DateTimeKind.Utc)))
            .ToList();

        var reversals = (await conn.QueryAsync<ReversalLine>(
            """
            SELECT r.id AS reversal_id, p.id AS payment_id, p.receipt_number, s.id AS student_id, s.name AS student_name,
                   p.amount, r.reason, r.reversed_at
            FROM payment_reversals r
            JOIN payments p ON p.id = r.payment_id
            JOIN students s ON s.id = p.student_id
            WHERE r.branch_id = @branchId AND r.reversed_at >= @startUtc AND r.reversed_at < @endUtc
            ORDER BY r.reversed_at, p.receipt_number
            """, new { branchId, startUtc, endUtc }))
            .Select(r => new ReportReversalDto(r.ReversalId, r.PaymentId, r.ReceiptNumber, r.StudentId, r.StudentName, r.Amount, r.Reason,
                DateTime.SpecifyKind(r.ReversedAt, DateTimeKind.Utc)))
            .ToList();

        var collected = payments.Sum(p => p.Amount);
        var reversed = reversals.Sum(r => r.Amount);
        return new CollectionReportDto(branchId, branchName, day.ToString("yyyy-MM-dd"), BangladeshTime.ZoneName,
            collected, reversed, collected - reversed, payments.Count, reversals.Count, payments, reversals);
    }

    /// <summary>Bonus: total due of every student enrolled at a branch, split by program.</summary>
    public async Task<BranchDueReportDto> DueReportAsync(Guid branchId, CancellationToken ct)
    {
        await using var conn = await ds.OpenConnectionAsync(ct);
        var branchName = await conn.QuerySingleOrDefaultAsync<string>("SELECT name FROM branches WHERE id = @branchId", new { branchId });
        if (branchName is null) throw ApiException.NotFound("Branch not found.", "BRANCH_NOT_FOUND");

        var rows = (await conn.QueryAsync<DueLine>(
            """
            SELECT pr.id AS program_id, pr.name AS program_name,
                   COUNT(*)::int AS student_count,
                   SUM(s.total_payable)::bigint AS total_payable,
                   SUM(COALESCE(pd.paid, 0))::bigint AS total_paid
            FROM students s
            JOIN programs pr ON pr.id = s.program_id
            LEFT JOIN LATERAL (
                SELECT SUM(pa.amount) AS paid FROM payments pa
                WHERE pa.student_id = s.id AND NOT EXISTS (SELECT 1 FROM payment_reversals r WHERE r.payment_id = pa.id)
            ) pd ON TRUE
            WHERE s.branch_id = @branchId
            GROUP BY pr.id, pr.name
            ORDER BY pr.name
            """, new { branchId })).ToList();

        var programs = rows.Select(r => new ProgramDueDto(r.ProgramId, r.ProgramName, r.StudentCount, r.TotalPayable, r.TotalPaid, r.TotalPayable - r.TotalPaid)).ToList();
        return new BranchDueReportDto(branchId, branchName, programs.Sum(p => p.StudentCount),
            programs.Sum(p => p.TotalPayable), programs.Sum(p => p.TotalPaid), programs.Sum(p => p.TotalDue), programs);
    }

    private sealed class PaymentLine
    {
        public Guid PaymentId { get; set; }
        public string ReceiptNumber { get; set; } = "";
        public Guid StudentId { get; set; }
        public string StudentName { get; set; } = "";
        public string StudentMobile { get; set; } = "";
        public long Amount { get; set; }
        public DateTime ReceivedAt { get; set; }
    }

    private sealed class ReversalLine
    {
        public Guid ReversalId { get; set; }
        public Guid PaymentId { get; set; }
        public string ReceiptNumber { get; set; } = "";
        public Guid StudentId { get; set; }
        public string StudentName { get; set; } = "";
        public long Amount { get; set; }
        public string Reason { get; set; } = "";
        public DateTime ReversedAt { get; set; }
    }

    private sealed class DueLine
    {
        public Guid ProgramId { get; set; }
        public string ProgramName { get; set; } = "";
        public int StudentCount { get; set; }
        public long TotalPayable { get; set; }
        public long TotalPaid { get; set; }
    }
}
