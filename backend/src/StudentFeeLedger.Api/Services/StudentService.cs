using Dapper;
using Npgsql;
using StudentFeeLedger.Api.Contracts;
using StudentFeeLedger.Api.Domain;
using StudentFeeLedger.Api.Infrastructure;

namespace StudentFeeLedger.Api.Services;

public sealed class StudentService(NpgsqlDataSource ds)
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;

    // ---------------- Enrolment ----------------

    public async Task<StudentDetailDto> EnrolAsync(CreateStudentRequest req, string? idempotencyKey, CancellationToken ct)
    {
        var name = Validate.Text(req.Name, "Student name", 2, 120);
        var mobile = Validate.Mobile(req.Mobile);
        if (req.BranchId is null) throw ApiException.BadRequest("Choose the branch where the student is enrolling.");
        if (req.ProgramId is null) throw ApiException.BadRequest("Choose a program.");
        if (req.CourseIds is null || req.CourseIds.Count == 0)
            throw ApiException.BadRequest("Choose at least one course.");
        if (req.CourseIds.Distinct().Count() != req.CourseIds.Count)
            throw ApiException.BadRequest("The same course was selected more than once.");

        var percent = req.DiscountPercent ?? 0m;
        if (!FeeMath.TryToBasisPoints(percent, out var basisPoints))
            throw ApiException.BadRequest("Discount must be between 0 and 100 with at most 2 digits after the decimal point.");

        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // Replay of an already-saved request (e.g. a double click or a retry after a network blip).
        if (idempotencyKey is not null)
        {
            var existing = await conn.QuerySingleOrDefaultAsync<Guid?>(
                "SELECT id FROM students WHERE idempotency_key = @idempotencyKey", new { idempotencyKey }, tx);
            if (existing is not null)
            {
                await tx.RollbackAsync(ct);
                return (await GetAsync(existing.Value, ct))!;
            }
        }

        var branchExists = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM branches WHERE id = @id)", new { id = req.BranchId }, tx);
        if (!branchExists) throw ApiException.NotFound("The selected branch does not exist.", "BRANCH_NOT_FOUND");

        var program = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT name FROM programs WHERE id = @id", new { id = req.ProgramId }, tx);
        if (program is null) throw ApiException.NotFound("The selected program does not exist.", "PROGRAM_NOT_FOUND");

        var ids = req.CourseIds.ToArray();
        var chosen = (await conn.QueryAsync<CourseSnapshot>(
            "SELECT id, name, fee, position FROM courses WHERE program_id = @programId AND id = ANY(@ids) ORDER BY position, name",
            new { programId = req.ProgramId, ids }, tx)).ToList();
        if (chosen.Count != ids.Length)
            throw ApiException.BadRequest("One or more selected courses do not belong to the selected program.", "COURSE_NOT_IN_PROGRAM");

        var fees = chosen.Select(c => c.Fee).ToList();
        var totalFee = fees.Sum();
        var totalDiscount = FeeMath.TotalDiscount(totalFee, basisPoints);
        var perCourse = FeeMath.AllocateDiscount(fees, basisPoints, totalDiscount);

        var studentId = Guid.NewGuid();
        try
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO students (id, name, mobile, branch_id, program_id, discount_percent,
                                      total_fee, total_discount, total_payable, idempotency_key)
                VALUES (@studentId, @name, @mobile, @branchId, @programId, @percent,
                        @totalFee, @totalDiscount, @payable, @idempotencyKey)
                """,
                new
                {
                    studentId, name, mobile, branchId = req.BranchId, programId = req.ProgramId, percent,
                    totalFee, totalDiscount, payable = totalFee - totalDiscount, idempotencyKey
                }, tx);

            for (var i = 0; i < chosen.Count; i++)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO student_courses (student_id, course_id, course_name, fee, discount, payable, position)
                    VALUES (@studentId, @courseId, @courseName, @fee, @discount, @payable, @position)
                    """,
                    new
                    {
                        studentId, courseId = chosen[i].Id, courseName = chosen[i].Name, fee = chosen[i].Fee,
                        discount = perCourse[i], payable = chosen[i].Fee - perCourse[i], position = i
                    }, tx);
            }

            await tx.CommitAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && idempotencyKey is not null)
        {
            // Two identical requests raced; the other one won. Return what it saved.
            await tx.RollbackAsync(ct);
            await using var c2 = await ds.OpenConnectionAsync(ct);
            var winner = await c2.QuerySingleAsync<Guid>("SELECT id FROM students WHERE idempotency_key = @idempotencyKey", new { idempotencyKey });
            return (await GetAsync(winner, ct))!;
        }

        return (await GetAsync(studentId, ct))!;
    }

    // ---------------- Queries ----------------

    public async Task<StudentPage> ListAsync(string? q, Guid? branchId, Guid? programId, bool? hasDue, int? limit, int? offset, CancellationToken ct)
    {
        var take = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);
        var skip = Math.Max(offset ?? 0, 0);

        var search = q?.Trim();
        string? namePattern = null, mobilePattern = null;
        if (!string.IsNullOrEmpty(search))
        {
            namePattern = "%" + EscapeLike(search) + "%";
            var digits = new string(search.Where(char.IsAsciiDigit).ToArray());
            if (digits.StartsWith("880") && digits.Length > 3) digits = digits[2..];
            if (digits.Length > 0) mobilePattern = "%" + digits + "%";
        }

        await using var conn = await ds.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<StudentRow>(
            $"""
            SELECT s.id, s.name, s.mobile, s.branch_id, b.name AS branch_name, s.program_id, p.name AS program_name,
                   s.discount_percent, s.total_fee, s.total_discount, s.total_payable,
                   COALESCE(pd.paid, 0) AS total_paid, s.total_payable - COALESCE(pd.paid, 0) AS due,
                   s.created_at, COUNT(*) OVER () AS total_count
            FROM students s
            JOIN branches b ON b.id = s.branch_id
            JOIN programs p ON p.id = s.program_id
            LEFT JOIN LATERAL (
                SELECT SUM(pa.amount) AS paid
                FROM payments pa
                WHERE pa.student_id = s.id
                  AND NOT EXISTS (SELECT 1 FROM payment_reversals r WHERE r.payment_id = pa.id)
            ) pd ON TRUE
            WHERE (@namePattern IS NULL OR s.name ILIKE @namePattern ESCAPE '\' OR (@mobilePattern IS NOT NULL AND s.mobile LIKE @mobilePattern))
              AND (@branchId IS NULL OR s.branch_id = @branchId)
              AND (@programId IS NULL OR s.program_id = @programId)
              AND (@hasDue IS NULL OR ((s.total_payable - COALESCE(pd.paid, 0)) > 0) = @hasDue)
            ORDER BY s.created_at DESC, s.id
            LIMIT @take OFFSET @skip
            """,
            new { namePattern, mobilePattern, branchId, programId, hasDue, take, skip })).ToList();

        var total = rows.Count > 0 ? (int)rows[0].TotalCount : await CountAsync(conn, namePattern, mobilePattern, branchId, programId, hasDue);
        return new StudentPage(rows.Select(r => r.ToSummary()).ToList(), total);
    }

    // When the requested page is past the end, the window-count row is absent, so ask separately.
    private static async Task<int> CountAsync(NpgsqlConnection conn, string? namePattern, string? mobilePattern, Guid? branchId, Guid? programId, bool? hasDue) =>
        (int)await conn.ExecuteScalarAsync<long>(
            """
            SELECT COUNT(*) FROM students s
            LEFT JOIN LATERAL (
                SELECT SUM(pa.amount) AS paid FROM payments pa
                WHERE pa.student_id = s.id AND NOT EXISTS (SELECT 1 FROM payment_reversals r WHERE r.payment_id = pa.id)
            ) pd ON TRUE
            WHERE (@namePattern IS NULL OR s.name ILIKE @namePattern ESCAPE '\' OR (@mobilePattern IS NOT NULL AND s.mobile LIKE @mobilePattern))
              AND (@branchId IS NULL OR s.branch_id = @branchId)
              AND (@programId IS NULL OR s.program_id = @programId)
              AND (@hasDue IS NULL OR ((s.total_payable - COALESCE(pd.paid, 0)) > 0) = @hasDue)
            """,
            new { namePattern, mobilePattern, branchId, programId, hasDue });

    public async Task<StudentDetailDto?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await ds.OpenConnectionAsync(ct);

        var s = await conn.QuerySingleOrDefaultAsync<StudentRow>(
            """
            SELECT s.id, s.name, s.mobile, s.branch_id, b.name AS branch_name, s.program_id, p.name AS program_name,
                   s.discount_percent, s.total_fee, s.total_discount, s.total_payable, 0::bigint AS total_paid, 0::bigint AS due,
                   s.created_at, 1 AS total_count
            FROM students s
            JOIN branches b ON b.id = s.branch_id
            JOIN programs p ON p.id = s.program_id
            WHERE s.id = @id
            """, new { id });
        if (s is null) return null;

        var courses = (await conn.QueryAsync<StudentCourseRow>(
            "SELECT course_id, course_name, fee, discount, payable FROM student_courses WHERE student_id = @id ORDER BY position",
            new { id })).Select(c => new StudentCourseDto(c.CourseId, c.CourseName, c.Fee, c.Discount, c.Payable)).ToList();

        var payments = (await conn.QueryAsync<PaymentRow>(PaymentSql + " WHERE p.student_id = @id ORDER BY p.created_at DESC, p.receipt_number DESC", new { id }))
            .Select(r => r.ToDto()).ToList();

        var paid = payments.Where(p => p.Reversal is null).Sum(p => p.Amount);
        return new StudentDetailDto(s.Id, s.Name, s.Mobile, s.BranchId, s.BranchName, s.ProgramId, s.ProgramName,
            s.DiscountPercent, s.TotalFee, s.TotalDiscount, s.TotalPayable, paid, s.TotalPayable - paid,
            DateTime.SpecifyKind(s.CreatedAt, DateTimeKind.Utc), courses, payments);
    }

    internal const string PaymentSql =
        """
        SELECT p.id, p.student_id, p.receipt_number, p.branch_id, b.name AS branch_name, p.amount, p.received_at, p.created_at,
               r.id AS reversal_id, r.reason AS reversal_reason, r.reversed_at AS reversal_reversed_at
        FROM payments p
        JOIN branches b ON b.id = p.branch_id
        LEFT JOIN payment_reversals r ON r.payment_id = p.id
        """;

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    // ---------------- Row types ----------------

    private sealed class CourseSnapshot
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public long Fee { get; set; }
        public int Position { get; set; }
    }

    private sealed class StudentCourseRow
    {
        public Guid CourseId { get; set; }
        public string CourseName { get; set; } = "";
        public long Fee { get; set; }
        public long Discount { get; set; }
        public long Payable { get; set; }
    }

    private sealed class StudentRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string Mobile { get; set; } = "";
        public Guid BranchId { get; set; }
        public string BranchName { get; set; } = "";
        public Guid ProgramId { get; set; }
        public string ProgramName { get; set; } = "";
        public decimal DiscountPercent { get; set; }
        public long TotalFee { get; set; }
        public long TotalDiscount { get; set; }
        public long TotalPayable { get; set; }
        public long TotalPaid { get; set; }
        public long Due { get; set; }
        public DateTime CreatedAt { get; set; }
        public long TotalCount { get; set; }

        public StudentSummaryDto ToSummary() => new(Id, Name, Mobile, BranchId, BranchName, ProgramId, ProgramName,
            DiscountPercent, TotalFee, TotalDiscount, TotalPayable, TotalPaid, Due, DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc));
    }

    internal sealed class PaymentRow
    {
        public Guid Id { get; set; }
        public Guid StudentId { get; set; }
        public string ReceiptNumber { get; set; } = "";
        public Guid BranchId { get; set; }
        public string BranchName { get; set; } = "";
        public long Amount { get; set; }
        public DateTime ReceivedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public Guid? ReversalId { get; set; }
        public string? ReversalReason { get; set; }
        public DateTime? ReversalReversedAt { get; set; }

        public PaymentDto ToDto(long? dueAfter = null) => new(
            Id, StudentId, ReceiptNumber, BranchId, BranchName, Amount,
            DateTime.SpecifyKind(ReceivedAt, DateTimeKind.Utc), DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc),
            ReversalId is null ? null : new ReversalInfoDto(ReversalId.Value, ReversalReason!, DateTime.SpecifyKind(ReversalReversedAt!.Value, DateTimeKind.Utc)),
            dueAfter);
    }
}
