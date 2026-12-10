using Dapper;
using Npgsql;
using StudentFeeLedger.Api.Contracts;
using StudentFeeLedger.Api.Domain;
using StudentFeeLedger.Api.Infrastructure;

namespace StudentFeeLedger.Api.Services;

/// <summary>
/// Taking money and reversing it. These are the two operations that must stay correct under concurrency
/// (many cashiers, many app instances), so all of the guarantees live in the database:
///
///  1. Every payment/reversal first takes a row lock on the STUDENT (SELECT ... FOR UPDATE). All work on one
///     student is therefore serialised across every instance; "due" is read only after the lock is held.
///  2. The receipt number comes from a per-branch counter row that is incremented inside the same
///     transaction as the payment insert. Rolled-back payments roll back their number too, so numbers are
///     gapless and never repeat.
///  3. Lock order is always student -> receipt counter, so transactions cannot deadlock each other.
///  4. Unique indexes (receipt number, one reversal per payment, idempotency keys) are the final safety net.
/// </summary>
public sealed class PaymentService(NpgsqlDataSource ds)
{
    private const string LockTimeout = "SET LOCAL lock_timeout = '8s'";

    // ---------------- Take payment ----------------

    public async Task<(PaymentDto Payment, bool Replayed)> TakePaymentAsync(
        Guid studentId, CreatePaymentRequest req, string? idempotencyKey, CancellationToken ct)
    {
        if (req.BranchId is null) throw ApiException.BadRequest("Choose the branch where the money is received.");
        var amount = Validate.WholeTaka(req.Amount, "Amount");
        var requestedAt = Validate.Instant(req.ReceivedAt, "receivedAt");
        var branchId = req.BranchId.Value;

        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await conn.ExecuteAsync(LockTimeout, transaction: tx);

        // (1) Serialise all money movement for this student.
        var payable = await conn.QuerySingleOrDefaultAsync<long?>(
            "SELECT total_payable FROM students WHERE id = @studentId FOR UPDATE", new { studentId }, tx);
        if (payable is null) throw ApiException.NotFound("Student not found.", "STUDENT_NOT_FOUND");

        // Idempotent replay (double click / retry after a lost response): return the original payment.
        if (idempotencyKey is not null)
        {
            var replay = await conn.QuerySingleOrDefaultAsync<StudentService.PaymentRow>(
                StudentService.PaymentSql + " WHERE p.student_id = @studentId AND p.idempotency_key = @idempotencyKey",
                new { studentId, idempotencyKey }, tx);
            if (replay is not null)
            {
                var dueNow = payable.Value - await PaidAsync(conn, studentId, tx);
                await tx.RollbackAsync(ct);
                return (replay.ToDto(dueNow), true);
            }
        }

        var branchCode = await conn.QuerySingleOrDefaultAsync<int?>(
            "SELECT code FROM branches WHERE id = @branchId", new { branchId }, tx);
        if (branchCode is null) throw ApiException.NotFound("The selected branch does not exist.", "BRANCH_NOT_FOUND");

        var now = await conn.QuerySingleAsync<DateTime>("SELECT clock_timestamp()", transaction: tx);
        var receivedAt = requestedAt ?? now;
        if (receivedAt > now)
            throw ApiException.Unprocessable("The payment time cannot be in the future.", "RECEIVED_AT_IN_FUTURE");

        // (2) due = totalPayable - sum(payments that have not been reversed)
        var due = payable.Value - await PaidAsync(conn, studentId, tx);
        if (amount > due)
            throw new ApiException(422, "AMOUNT_EXCEEDS_DUE",
                due == 0
                    ? "This student has no due left - nothing more can be collected."
                    : $"The amount ({Money(amount)}) is more than the student's due ({Money(due)}). Collect at most {Money(due)}.")
            {
                Extensions = new Dictionary<string, object?> { ["due"] = due, ["requested"] = amount }
            };

        // (3) Next receipt number for this branch, inside the same transaction.
        var serial = await conn.QuerySingleAsync<long>(
            "UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id = @branchId RETURNING last_seq",
            new { branchId }, tx);
        if (serial > ReceiptNumber.MaxSerial)
            throw ApiException.Unprocessable("This branch has used all of its receipt numbers.", "RECEIPT_RANGE_EXHAUSTED");
        var receipt = ReceiptNumber.Format(branchCode.Value, serial);

        var paymentId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO payments (id, student_id, branch_id, receipt_number, amount, received_at, created_at, idempotency_key)
            VALUES (@paymentId, @studentId, @branchId, @receipt, @amount, @receivedAt, @now, @idempotencyKey)
            """,
            new { paymentId, studentId, branchId, receipt, amount, receivedAt, now, idempotencyKey }, tx);

        var row = await conn.QuerySingleAsync<StudentService.PaymentRow>(
            StudentService.PaymentSql + " WHERE p.id = @paymentId", new { paymentId }, tx);
        await tx.CommitAsync(ct);
        return (row.ToDto(due - amount), false);
    }

    // ---------------- Reverse payment ----------------

    public async Task<(ReversalDto Reversal, bool Replayed)> ReverseAsync(
        Guid paymentId, ReversePaymentRequest req, string? idempotencyKey, CancellationToken ct)
    {
        var reason = Validate.Text(req.Reason, "Reason", 3, 500);

        await using var conn = await ds.OpenConnectionAsync(ct);

        // Find the owning student first (immutable fact), then lock that student.
        var head = await conn.QuerySingleOrDefaultAsync<PaymentHead>(
            "SELECT student_id, branch_id, receipt_number, amount FROM payments WHERE id = @paymentId", new { paymentId });
        if (head is null) throw ApiException.NotFound("Payment not found.", "PAYMENT_NOT_FOUND");

        await using var tx = await conn.BeginTransactionAsync(ct);
        await conn.ExecuteAsync(LockTimeout, transaction: tx);
        await conn.ExecuteAsync("SELECT 1 FROM students WHERE id = @id FOR UPDATE", new { id = head.StudentId }, tx);

        var existing = await conn.QuerySingleOrDefaultAsync<ExistingReversal>(
            "SELECT id, reason, reversed_at, idempotency_key FROM payment_reversals WHERE payment_id = @paymentId", new { paymentId }, tx);

        if (existing is not null)
        {
            // Same request replayed -> same answer. Anything else is a genuine second reversal -> 409.
            if (idempotencyKey is not null && existing.IdempotencyKey == idempotencyKey)
            {
                var dueNow = await DueAsync(conn, head.StudentId, tx);
                await tx.RollbackAsync(ct);
                return (Build(existing.Id, paymentId, head, existing.Reason, existing.ReversedAt, dueNow), true);
            }
            throw ApiException.Conflict(
                $"Payment {head.ReceiptNumber} has already been reversed. A payment can be reversed only once.",
                "ALREADY_REVERSED");
        }

        var now = await conn.QuerySingleAsync<DateTime>("SELECT clock_timestamp()", transaction: tx);
        var reversalId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO payment_reversals (id, payment_id, branch_id, reason, reversed_at, idempotency_key)
            VALUES (@reversalId, @paymentId, @branchId, @reason, @now, @idempotencyKey)
            """,
            new { reversalId, paymentId, branchId = head.BranchId, reason, now, idempotencyKey }, tx);

        var due = await DueAsync(conn, head.StudentId, tx);
        await tx.CommitAsync(ct);
        return (Build(reversalId, paymentId, head, reason, now, due), false);
    }

    private static ReversalDto Build(Guid id, Guid paymentId, PaymentHead head, string reason, DateTime reversedAt, long due) =>
        new(id, paymentId, head.StudentId, head.ReceiptNumber, head.BranchId, head.Amount, reason,
            DateTime.SpecifyKind(reversedAt, DateTimeKind.Utc), due);

    private sealed class PaymentHead
    {
        public Guid StudentId { get; set; }
        public Guid BranchId { get; set; }
        public string ReceiptNumber { get; set; } = "";
        public long Amount { get; set; }
    }

    private sealed class ExistingReversal
    {
        public Guid Id { get; set; }
        public string Reason { get; set; } = "";
        public DateTime ReversedAt { get; set; }
        public string? IdempotencyKey { get; set; }
    }

    // ---------------- Helpers ----------------

    private static async Task<long> PaidAsync(NpgsqlConnection conn, Guid studentId, NpgsqlTransaction tx) =>
        await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(p.amount), 0)
            FROM payments p
            WHERE p.student_id = @studentId
              AND NOT EXISTS (SELECT 1 FROM payment_reversals r WHERE r.payment_id = p.id)
            """, new { studentId }, tx);

    private static async Task<long> DueAsync(NpgsqlConnection conn, Guid studentId, NpgsqlTransaction tx)
    {
        var payable = await conn.QuerySingleAsync<long>("SELECT total_payable FROM students WHERE id = @studentId", new { studentId }, tx);
        return payable - await PaidAsync(conn, studentId, tx);
    }

    private static string Money(long taka) => $"৳{taka:N0}";
}
