using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using StudentFeeLedger.Api.Domain;

namespace StudentFeeLedger.Tests;

/// <summary>Runs only when TEST_POSTGRES_CONNECTION is set; otherwise the tests are reported as skipped.</summary>
public sealed class RequiresDatabaseFactAttribute : FactAttribute
{
    public RequiresDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION")))
            Skip = "Set TEST_POSTGRES_CONNECTION to run database integration tests (see README).";
    }
}

public sealed class ApiFixture : IDisposable
{
    public WebApplicationFactory<Program>? Factory { get; }
    public HttpClient Client { get; }
    public string? Connection { get; }

    public ApiFixture()
    {
        Connection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(Connection))
        {
            Client = new HttpClient();
            return;
        }

        Environment.SetEnvironmentVariable("POSTGRES_CONNECTION", Connection);
        Environment.SetEnvironmentVariable("REDIS_CONNECTION", Environment.GetEnvironmentVariable("TEST_REDIS_CONNECTION") ?? "");
        Factory = new WebApplicationFactory<Program>();
        Client = Factory.CreateClient();
    }

    public void Dispose()
    {
        Client.Dispose();
        Factory?.Dispose();
    }
}

public sealed class LedgerIntegrationTests(ApiFixture fx) : IClassFixture<ApiFixture>
{
    private HttpClient Http => fx.Client;

    // ---------- tiny API helpers ----------

    private static string Uniq(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..24];

    private async Task<JsonElement> Ok(HttpResponseMessage r, HttpStatusCode expected = HttpStatusCode.Created)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"Expected {expected} but got {(int)r.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private async Task<Guid> CreateBranch(string? name = null) =>
        (await Ok(await Http.PostAsJsonAsync("/branches", new { name = name ?? Uniq("Branch") }))).GetProperty("id").GetGuid();

    private async Task<int> BranchCode(Guid id)
    {
        var all = await Ok(await Http.GetAsync("/branches"), HttpStatusCode.OK);
        return all.EnumerateArray().First(b => b.GetProperty("id").GetGuid() == id).GetProperty("code").GetInt32();
    }

    private async Task<(Guid ProgramId, List<(Guid Id, long Fee)> Courses)> CreateProgram(params long[] fees)
    {
        var courses = fees.Select((f, i) => new { name = $"Course {i + 1}", fee = f }).ToArray();
        var p = await Ok(await Http.PostAsJsonAsync("/programs", new { name = Uniq("Program"), courses }));
        return (p.GetProperty("id").GetGuid(),
            p.GetProperty("courses").EnumerateArray().Select(c => (c.GetProperty("id").GetGuid(), c.GetProperty("fee").GetInt64())).ToList());
    }

    private async Task<JsonElement> Enrol(Guid branch, Guid program, IEnumerable<Guid> courseIds, decimal discount = 0, string? name = null) =>
        await Ok(await Http.PostAsJsonAsync("/students", new
        {
            name = name ?? "Test Student",
            mobile = "017" + Random.Shared.Next(10_000_000, 99_999_999),
            branchId = branch,
            programId = program,
            courseIds,
            discountPercent = discount
        }));

    private Task<HttpResponseMessage> Pay(Guid student, Guid branch, long amount, string? key = null, string? receivedAt = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{student}/payments")
        {
            Content = JsonContent.Create(new { branchId = branch, amount, receivedAt })
        };
        if (key is not null) req.Headers.Add("Idempotency-Key", key);
        return Http.SendAsync(req);
    }

    private Task<HttpResponseMessage> Reverse(Guid payment, string? key = null, string reason = "Entered by mistake")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/payments/{payment}/reversal") { Content = JsonContent.Create(new { reason }) };
        if (key is not null) req.Headers.Add("Idempotency-Key", key);
        return Http.SendAsync(req);
    }

    private async Task<JsonElement> Student(Guid id) => await Ok(await Http.GetAsync($"/students/{id}"), HttpStatusCode.OK);

    private async Task<(Guid Branch, Guid Student)> NewStudent(long fee = 10_000, decimal discount = 0)
    {
        var branch = await CreateBranch();
        var (program, courses) = await CreateProgram(fee);
        var s = await Enrol(branch, program, courses.Select(c => c.Id), discount);
        return (branch, s.GetProperty("id").GetGuid());
    }

    // ---------- enrolment & money rules ----------

    [RequiresDatabaseFact]
    public async Task Enrolment_ComputesDiscountWithHalfUpRoundingAndPerCourseBreakdown()
    {
        var branch = await CreateBranch();
        var (program, courses) = await CreateProgram(100, 75);   // total 175 -> 50% = 87.5 -> 88
        var s = await Enrol(branch, program, courses.Select(c => c.Id), 50);

        Assert.Equal(175, s.GetProperty("totalFee").GetInt64());
        Assert.Equal(88, s.GetProperty("totalDiscount").GetInt64());
        Assert.Equal(87, s.GetProperty("totalPayable").GetInt64());
        Assert.Equal(87, s.GetProperty("due").GetInt64());

        var perCourse = s.GetProperty("courses").EnumerateArray().ToList();
        Assert.Equal(88, perCourse.Sum(c => c.GetProperty("discount").GetInt64()));
        Assert.Equal(87, perCourse.Sum(c => c.GetProperty("payable").GetInt64()));
    }

    [RequiresDatabaseFact]
    public async Task ChangingCourseFeeLater_DoesNotTouchExistingStudents()
    {
        var branch = await CreateBranch();
        var (program, courses) = await CreateProgram(10_000);
        var old = await Enrol(branch, program, courses.Select(c => c.Id), 10);
        var oldId = old.GetProperty("id").GetGuid();

        var patch = await Http.PatchAsJsonAsync($"/courses/{courses[0].Id}", new { fee = 20_000 });
        await Ok(patch, HttpStatusCode.OK);

        var after = await Student(oldId);
        Assert.Equal(10_000, after.GetProperty("totalFee").GetInt64());
        Assert.Equal(1_000, after.GetProperty("totalDiscount").GetInt64());
        Assert.Equal(9_000, after.GetProperty("totalPayable").GetInt64());
        Assert.Equal(9_000, after.GetProperty("due").GetInt64());

        var fresh = await Enrol(branch, program, courses.Select(c => c.Id), 10);
        Assert.Equal(20_000, fresh.GetProperty("totalFee").GetInt64());
    }

    [RequiresDatabaseFact]
    public async Task Payment_AboveDue_Returns422_AndExactDueIsAccepted()
    {
        var (branch, student) = await NewStudent(1_000);

        var tooMuch = await Pay(student, branch, 1_001);
        Assert.Equal((HttpStatusCode)422, tooMuch.StatusCode);

        await Ok(await Pay(student, branch, 400));
        var over = await Pay(student, branch, 601);
        Assert.Equal((HttpStatusCode)422, over.StatusCode);
        await Ok(await Pay(student, branch, 600));

        var s = await Student(student);
        Assert.Equal(0, s.GetProperty("due").GetInt64());
        Assert.Equal(1_000, s.GetProperty("totalPaid").GetInt64());
        Assert.Equal((HttpStatusCode)422, (await Pay(student, branch, 1)).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task InvalidInput_IsRejectedWithClearMessages()
    {
        var (branch, student) = await NewStudent();
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(student, branch, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(student, branch, -5)).StatusCode);

        var decimals = await Http.PostAsJsonAsync($"/students/{student}/payments", new { branchId = branch, amount = 10.5 });
        Assert.Equal(HttpStatusCode.BadRequest, decimals.StatusCode);

        var future = await Pay(student, branch, 10, receivedAt: DateTimeOffset.UtcNow.AddHours(2).ToString("o"));
        Assert.Equal((HttpStatusCode)422, future.StatusCode);

        var noOffset = await Pay(student, branch, 10, receivedAt: "2026-01-01T10:00:00");
        Assert.Equal(HttpStatusCode.BadRequest, noOffset.StatusCode);

        var garbage = await Http.PostAsync($"/students/{student}/payments", new StringContent("{ nope", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, garbage.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await Pay(Guid.NewGuid(), branch, 10)).StatusCode);
    }

    // ---------- concurrency ----------

    [RequiresDatabaseFact]
    public async Task ConcurrentPayments_CanNeverExceedTheDue()
    {
        var (branch, student) = await NewStudent(1_000);

        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Pay(student, branch, 100)));
        var ok = results.Count(r => r.StatusCode == HttpStatusCode.Created);
        var rejected = results.Count(r => (int)r.StatusCode == 422);

        Assert.Equal(10, ok);
        Assert.Equal(30, rejected);
        var s = await Student(student);
        Assert.Equal(0, s.GetProperty("due").GetInt64());
        Assert.Equal(1_000, s.GetProperty("totalPaid").GetInt64());
    }

    [RequiresDatabaseFact]
    public async Task ConcurrentPayments_ProduceGaplessUniqueReceiptNumbersPerBranch()
    {
        var branchA = await CreateBranch();
        var branchB = await CreateBranch();
        var codeA = await BranchCode(branchA);
        var codeB = await BranchCode(branchB);
        Assert.NotEqual(codeA, codeB);

        var (program, courses) = await CreateProgram(100_000);
        var students = new List<Guid>();
        for (var i = 0; i < 6; i++)
            students.Add((await Enrol(branchA, program, courses.Select(c => c.Id))).GetProperty("id").GetGuid());

        // Mix of valid payments and rejected ones (over-due), at two different branches, all at once.
        var calls = new List<Task<HttpResponseMessage>>();
        for (var i = 0; i < 90; i++)
            calls.Add(Pay(students[i % students.Count], i % 3 == 0 ? branchB : branchA, 50));
        for (var i = 0; i < 15; i++)
            calls.Add(Pay(students[i % students.Count], branchA, 10_000_000)); // always rejected
        var responses = await Task.WhenAll(calls);

        Assert.Equal(15, responses.Count(r => (int)r.StatusCode == 422));
        var receipts = new List<string>();
        foreach (var r in responses.Where(r => r.StatusCode == HttpStatusCode.Created))
            receipts.Add((await Ok(r)).GetProperty("receiptNumber").GetString()!);

        Assert.Equal(90, receipts.Count);
        Assert.All(receipts, x => Assert.Equal(10, x.Length));
        Assert.Equal(receipts.Count, receipts.Distinct().Count());

        var a = receipts.Where(x => x.StartsWith(codeA.ToString())).Select(x => long.Parse(x[3..])).OrderBy(x => x).ToList();
        var b = receipts.Where(x => x.StartsWith(codeB.ToString())).Select(x => long.Parse(x[3..])).OrderBy(x => x).ToList();
        Assert.Equal(Enumerable.Range(1, a.Count).Select(x => (long)x), a);   // 1..n with no gap, no repeat
        Assert.Equal(Enumerable.Range(1, b.Count).Select(x => (long)x), b);
        Assert.Equal(60, a.Count);
        Assert.Equal(30, b.Count);
    }

    [RequiresDatabaseFact]
    public async Task FailedPayments_DoNotBurnReceiptNumbers()
    {
        var (branch, student) = await NewStudent(1_000);
        var first = await Ok(await Pay(student, branch, 100));
        Assert.Equal((HttpStatusCode)422, (await Pay(student, branch, 999_999)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(student, branch, 0)).StatusCode);
        var second = await Ok(await Pay(student, branch, 100));

        var n1 = long.Parse(first.GetProperty("receiptNumber").GetString()![3..]);
        var n2 = long.Parse(second.GetProperty("receiptNumber").GetString()![3..]);
        Assert.Equal(n1 + 1, n2);
    }

    [RequiresDatabaseFact]
    public async Task ReversalIsOneShot_EvenUnderConcurrency_AndNumbersAreNeverReused()
    {
        var (branch, student) = await NewStudent(1_000);
        var pay = await Ok(await Pay(student, branch, 400));
        var paymentId = pay.GetProperty("id").GetGuid();
        var receipt = pay.GetProperty("receiptNumber").GetString();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Reverse(paymentId)));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var s = await Student(student);
        Assert.Equal(1_000, s.GetProperty("due").GetInt64());
        Assert.Equal(0, s.GetProperty("totalPaid").GetInt64());

        var next = await Ok(await Pay(student, branch, 400));
        Assert.NotEqual(receipt, next.GetProperty("receiptNumber").GetString());
    }

    [RequiresDatabaseFact]
    public async Task ReversalFreesUpDue_SoThatMoneyCanBeCollectedAgain()
    {
        var (branch, student) = await NewStudent(500);
        var p = await Ok(await Pay(student, branch, 500));
        Assert.Equal((HttpStatusCode)422, (await Pay(student, branch, 1)).StatusCode);

        await Ok(await Reverse(p.GetProperty("id").GetGuid()));
        await Ok(await Pay(student, branch, 500));
        Assert.Equal(0, (await Student(student)).GetProperty("due").GetInt64());
    }

    [RequiresDatabaseFact]
    public async Task DoubleSubmit_WithSameIdempotencyKey_CreatesOnePaymentAndOneReversal()
    {
        var (branch, student) = await NewStudent(1_000);
        var key = Guid.NewGuid().ToString();

        var both = await Task.WhenAll(Pay(student, branch, 300, key), Pay(student, branch, 300, key));
        var bodies = new List<JsonElement>();
        foreach (var r in both) bodies.Add(await Ok(r, r.StatusCode)); // 201 + 200 in either order
        Assert.Equal(bodies[0].GetProperty("id").GetGuid(), bodies[1].GetProperty("id").GetGuid());
        Assert.Equal(1, (await Student(student)).GetProperty("payments").GetArrayLength());
        Assert.Equal(300, (await Student(student)).GetProperty("totalPaid").GetInt64());

        var paymentId = bodies[0].GetProperty("id").GetGuid();
        var revKey = Guid.NewGuid().ToString();
        var revs = await Task.WhenAll(Reverse(paymentId, revKey), Reverse(paymentId, revKey));
        Assert.All(revs, r => Assert.True(r.IsSuccessStatusCode, $"unexpected {(int)r.StatusCode}"));
        Assert.Equal(1_000, (await Student(student)).GetProperty("due").GetInt64());
    }

    // ---------- reports ----------

    [RequiresDatabaseFact]
    public async Task CollectionReport_CountsPaymentsOnReceivedDay_AndReversalsOnReversalDay()
    {
        var branch = await CreateBranch();
        var other = await CreateBranch();
        var (program, courses) = await CreateProgram(10_000);
        var student = (await Enrol(branch, program, courses.Select(c => c.Id))).GetProperty("id").GetGuid();

        var today = BangladeshTime.Today();
        var yesterday = today.AddDays(-1);
        var yesterdayNoon = $"{yesterday:yyyy-MM-dd}T12:00:00+06:00";

        var old = await Ok(await Pay(student, branch, 700, receivedAt: yesterdayNoon));
        var current = await Ok(await Pay(student, branch, 300));
        await Ok(await Pay(student, other, 100));   // taken at a different branch

        async Task<JsonElement> Report(Guid b, DateOnly d) => await Ok(await Http.GetAsync($"/branches/{b}/collections?date={d:yyyy-MM-dd}"), HttpStatusCode.OK);

        var yBefore = await Report(branch, yesterday);
        Assert.Equal(700, yBefore.GetProperty("totalCollected").GetInt64());
        Assert.Equal(0, yBefore.GetProperty("totalReversed").GetInt64());
        var tBefore = await Report(branch, today);
        Assert.Equal(300, tBefore.GetProperty("totalCollected").GetInt64());

        // Reverse the OLD (yesterday's) payment today.
        await Ok(await Reverse(old.GetProperty("id").GetGuid()));

        var yAfter = await Report(branch, yesterday);
        Assert.Equal(yBefore.GetRawText(), yAfter.GetRawText());          // yesterday never changes

        var tAfter = await Report(branch, today);
        Assert.Equal(300, tAfter.GetProperty("totalCollected").GetInt64());
        Assert.Equal(700, tAfter.GetProperty("totalReversed").GetInt64()); // counted on the day it was reversed
        Assert.Equal(-400, tAfter.GetProperty("netCollection").GetInt64());
        Assert.Equal(1, tAfter.GetProperty("reversals").GetArrayLength());

        var otherToday = await Report(other, today);                       // reversal stays with the ORIGINAL branch
        Assert.Equal(100, otherToday.GetProperty("totalCollected").GetInt64());
        Assert.Equal(0, otherToday.GetProperty("totalReversed").GetInt64());
        Assert.Equal(current.GetProperty("receiptNumber").GetString(),
            tAfter.GetProperty("payments")[0].GetProperty("receiptNumber").GetString());
    }

    [RequiresDatabaseFact]
    public async Task DayBoundary_UsesDhakaTime_NotUtc()
    {
        var (branch, student) = await NewStudent(10_000);
        var day = BangladeshTime.Today().AddDays(-3);
        // 00:30 Dhaka is still the *previous* day in UTC; 23:30 Dhaka is the same UTC day.
        await Ok(await Pay(student, branch, 100, receivedAt: $"{day:yyyy-MM-dd}T00:30:00+06:00"));
        await Ok(await Pay(student, branch, 200, receivedAt: $"{day:yyyy-MM-dd}T23:30:00+06:00"));
        await Ok(await Pay(student, branch, 400, receivedAt: $"{day.AddDays(1):yyyy-MM-dd}T00:00:00+06:00"));

        var r = await Ok(await Http.GetAsync($"/branches/{branch}/collections?date={day:yyyy-MM-dd}"), HttpStatusCode.OK);
        Assert.Equal(300, r.GetProperty("totalCollected").GetInt64());
        Assert.Equal(2, r.GetProperty("paymentCount").GetInt32());
    }

    [RequiresDatabaseFact]
    public async Task ReceiptPrefix_IdentifiesThePayingBranch()
    {
        var home = await CreateBranch();
        var counter = await CreateBranch();
        var (program, courses) = await CreateProgram(5_000);
        var student = (await Enrol(home, program, courses.Select(c => c.Id))).GetProperty("id").GetGuid();

        var p = await Ok(await Pay(student, counter, 100));
        Assert.StartsWith((await BranchCode(counter)).ToString(), p.GetProperty("receiptNumber").GetString());
        Assert.Equal(counter, p.GetProperty("branchId").GetGuid());
    }

    // ---------- lists, search, bonus, safety nets ----------

    [RequiresDatabaseFact]
    public async Task StudentList_SupportsSearchByNameAndMobile_AndShowsDue()
    {
        var branch = await CreateBranch();
        var (program, courses) = await CreateProgram(2_000);
        var marker = Guid.NewGuid().ToString("N")[..8];
        var s = await Enrol(branch, program, courses.Select(c => c.Id), 0, name: $"Zed {marker}");
        var mobile = s.GetProperty("mobile").GetString()!;
        await Ok(await Pay(s.GetProperty("id").GetGuid(), branch, 500));

        var byName = await Ok(await Http.GetAsync($"/students?q={marker}"), HttpStatusCode.OK);
        Assert.Equal(1, byName.GetArrayLength());
        Assert.Equal(1_500, byName[0].GetProperty("due").GetInt64());
        Assert.Equal(500, byName[0].GetProperty("totalPaid").GetInt64());

        var byMobile = await Ok(await Http.GetAsync($"/students?q={mobile}"), HttpStatusCode.OK);
        Assert.Equal(1, byMobile.GetArrayLength());
        var byIntl = await Ok(await Http.GetAsync($"/students?q=%2B88{mobile}"), HttpStatusCode.OK);
        Assert.Equal(1, byIntl.GetArrayLength());

        var nothing = await Ok(await Http.GetAsync("/students?q=%25_%25no-such-student"), HttpStatusCode.OK);
        Assert.Equal(0, nothing.GetArrayLength());
    }

    [RequiresDatabaseFact]
    public async Task BranchDueReport_GroupsByProgram()
    {
        var branch = await CreateBranch();
        var (p1, c1) = await CreateProgram(1_000);
        var (p2, c2) = await CreateProgram(3_000);
        var a = await Enrol(branch, p1, c1.Select(c => c.Id));
        await Enrol(branch, p1, c1.Select(c => c.Id), 50);
        await Enrol(branch, p2, c2.Select(c => c.Id));
        await Ok(await Pay(a.GetProperty("id").GetGuid(), branch, 400));

        var r = await Ok(await Http.GetAsync($"/branches/{branch}/due-report"), HttpStatusCode.OK);
        Assert.Equal(3, r.GetProperty("studentCount").GetInt32());
        Assert.Equal(1_000 + 500 + 3_000 - 400, r.GetProperty("totalDue").GetInt64());
        Assert.Equal(2, r.GetProperty("programs").GetArrayLength());
    }

    [RequiresDatabaseFact]
    public async Task DuplicateNames_AreRejectedWith409()
    {
        var name = Uniq("Dup");
        await Ok(await Http.PostAsJsonAsync("/branches", new { name }));
        Assert.Equal(HttpStatusCode.Conflict, (await Http.PostAsJsonAsync("/branches", new { name = name.ToUpperInvariant() })).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task Database_RefusesToEditOrDeleteLedgerRows()
    {
        var (branch, student) = await NewStudent(1_000);
        var pay = await Ok(await Pay(student, branch, 100));
        var id = pay.GetProperty("id").GetGuid();

        await using var conn = new NpgsqlConnection(fx.Connection);
        await conn.OpenAsync();
        await using var update = new NpgsqlCommand("UPDATE payments SET amount = 1 WHERE id = @id", conn);
        update.Parameters.AddWithValue("id", id);
        await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        await using var delete = new NpgsqlCommand("DELETE FROM payments WHERE id = @id", conn);
        delete.Parameters.AddWithValue("id", id);
        await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
    }
}
