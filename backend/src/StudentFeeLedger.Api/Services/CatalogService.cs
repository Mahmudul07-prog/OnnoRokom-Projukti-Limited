using Dapper;
using Npgsql;
using StudentFeeLedger.Api.Contracts;
using StudentFeeLedger.Api.Infrastructure;

namespace StudentFeeLedger.Api.Services;

/// <summary>Branches, programs and courses (admin setup + reference data).</summary>
public sealed class CatalogService(NpgsqlDataSource ds, ICacheService cache)
{
    private static readonly TimeSpan ReferenceTtl = TimeSpan.FromMinutes(5);

    // ---------------- Branches ----------------

    public async Task<BranchDto> CreateBranchAsync(CreateBranchRequest req, CancellationToken ct)
    {
        var name = Validate.Text(req.Name, "Branch name", 2, 100);
        var address = Validate.OptionalText(req.Address, "Address", 200);

        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            // Serialise branch creation so two admins cannot be handed the same 3-digit code.
            await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(727002)", transaction: tx);

            var code = await conn.QuerySingleAsync<int>("SELECT COALESCE(MAX(code), 99) + 1 FROM branches", transaction: tx);
            if (code > 999)
                throw ApiException.Unprocessable(
                    "The maximum of 900 branches has been reached (receipt numbers carry a 3-digit branch code).",
                    "BRANCH_LIMIT_REACHED");

            var row = await conn.QuerySingleAsync<BranchRow>(
                """
                INSERT INTO branches (id, code, name, address)
                VALUES (@id, @code, @name, @address)
                RETURNING id, code, name, address, created_at
                """,
                new { id = Guid.NewGuid(), code, name, address }, tx);

            await conn.ExecuteAsync("INSERT INTO receipt_counters (branch_id, last_seq) VALUES (@id, 0)", new { id = row.Id }, tx);
            await tx.CommitAsync(ct);
            await cache.InvalidateAsync(CacheKeys.Branches);
            return row.ToDto();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw ApiException.Conflict($"A branch named \"{name}\" already exists.", "BRANCH_EXISTS");
        }
    }

    public Task<IReadOnlyList<BranchDto>> GetBranchesAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync<IReadOnlyList<BranchDto>>(CacheKeys.Branches, ReferenceTtl, async () =>
        {
            await using var conn = await ds.OpenConnectionAsync(ct);
            var rows = await conn.QueryAsync<BranchRow>(
                "SELECT id, code, name, address, created_at FROM branches ORDER BY code");
            return rows.Select(r => r.ToDto()).ToList();
        });

    // ---------------- Programs & courses ----------------

    public async Task<ProgramDto> CreateProgramAsync(CreateProgramRequest req, CancellationToken ct)
    {
        var name = Validate.Text(req.Name, "Program name", 2, 150);
        if (req.Courses is null || req.Courses.Count == 0)
            throw ApiException.BadRequest("A program needs at least one course.");
        if (req.Courses.Count > 50)
            throw ApiException.BadRequest("A program can have at most 50 courses.");

        var courses = new List<(Guid Id, string Name, long Fee, int Position)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < req.Courses.Count; i++)
        {
            var c = req.Courses[i];
            var cname = Validate.Text(c?.Name, $"Course #{i + 1} name", 1, 150);
            var fee = Validate.WholeTaka(c?.Fee, $"Fee of course \"{cname}\"");
            if (!seen.Add(cname))
                throw ApiException.BadRequest($"Course \"{cname}\" is listed twice in this program.");
            courses.Add((Guid.NewGuid(), cname, fee, i));
        }

        var programId = Guid.NewGuid();
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            await conn.ExecuteAsync("INSERT INTO programs (id, name) VALUES (@programId, @name)", new { programId, name }, tx);
            foreach (var c in courses)
                await conn.ExecuteAsync(
                    "INSERT INTO courses (id, program_id, name, fee, position) VALUES (@Id, @programId, @Name, @Fee, @Position)",
                    new { c.Id, programId, c.Name, c.Fee, c.Position }, tx);
            await tx.CommitAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw ApiException.Conflict($"A program named \"{name}\" already exists.", "PROGRAM_EXISTS");
        }

        await cache.InvalidateAsync(CacheKeys.Programs);
        return new ProgramDto(programId, name, courses.Select(c => new CourseDto(c.Id, c.Name, c.Fee)).ToList());
    }

    public Task<IReadOnlyList<ProgramDto>> GetProgramsAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync<IReadOnlyList<ProgramDto>>(CacheKeys.Programs, ReferenceTtl, async () =>
        {
            await using var conn = await ds.OpenConnectionAsync(ct);
            var programs = (await conn.QueryAsync<ProgramRow>("SELECT id, name FROM programs ORDER BY created_at, name")).ToList();
            var courses = (await conn.QueryAsync<CourseRow>(
                "SELECT id, program_id, name, fee FROM courses ORDER BY program_id, position, name")).ToLookup(c => c.ProgramId);
            return programs
                .Select(p => new ProgramDto(p.Id, p.Name, courses[p.Id].Select(c => new CourseDto(c.Id, c.Name, c.Fee)).ToList()))
                .ToList();
        });

    /// <summary>
    /// Changes the course fee for FUTURE enrolments only. Existing students keep the fee they enrolled at
    /// (it is copied into student_courses when they enrol), so their fee/discount/payable/due never change.
    /// </summary>
    public async Task<CourseFeeUpdatedDto> UpdateCourseFeeAsync(Guid courseId, UpdateCourseRequest req, CancellationToken ct)
    {
        var fee = Validate.WholeTaka(req.Fee, "Fee");
        await using var conn = await ds.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<CourseRow>(
            """
            UPDATE courses SET fee = @fee, updated_at = clock_timestamp()
            WHERE id = @courseId
            RETURNING id, program_id, name, fee
            """,
            new { courseId, fee });
        if (row is null) throw ApiException.NotFound("Course not found.", "COURSE_NOT_FOUND");

        await cache.InvalidateAsync(CacheKeys.Programs);
        return new CourseFeeUpdatedDto(row.Id, row.ProgramId, row.Name, row.Fee);
    }

    // ---------------- Row types (Dapper maps snake_case -> PascalCase) ----------------

    private sealed class BranchRow
    {
        public Guid Id { get; set; }
        public int Code { get; set; }
        public string Name { get; set; } = "";
        public string? Address { get; set; }
        public DateTime CreatedAt { get; set; }
        public BranchDto ToDto() => new(Id, Code, Name, Address, DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc));
    }

    private sealed class ProgramRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class CourseRow
    {
        public Guid Id { get; set; }
        public Guid ProgramId { get; set; }
        public string Name { get; set; } = "";
        public long Fee { get; set; }
    }
}
