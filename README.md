# Student Fee & Due Ledger

A fee-collection system for a multi-branch IT training institute: admin setup (branches, programs, course fees), student
admission with discounts, payments with gapless per-branch receipt numbers, safe reversals, a student ledger, and a daily
collection report. Cashiers and admins do everything from the React UI.

| Layer    | Technology                                                            |
|----------|-----------------------------------------------------------------------|
| Backend  | C# / .NET 8 (minimal API), Dapper + Npgsql, StackExchange.Redis       |
| Database | PostgreSQL 16 (schema is created automatically on first start)        |
| Cache    | Redis (reference-data cache; optional, the system works without it)   |
| Frontend | React 19 + TypeScript + Vite, React Router, plain CSS design system   |

```
backend/    .NET solution  (src/StudentFeeLedger.Api, tests/StudentFeeLedger.Tests)
frontend/   React app
loadtest/   load / correctness test script (bonus)
docker-compose.yml, README.md, DECISIONS.md, AI_USAGE.md
```

## 1. Run it

### Option A - Docker (everything in one command)

```powershell
docker compose up --build
```

UI: <http://localhost:5173> · API: <http://localhost:8080> · health: <http://localhost:8080/health>

### Option B - run the pieces yourself

Prerequisites: .NET SDK 8+, Node.js 20+, a PostgreSQL 14+ and a Redis. If you do not have them installed, Docker can
provide just those two:

```powershell
docker compose up -d postgres redis
```

**Backend** (listens on <http://localhost:8080>):

```powershell
cd backend
dotnet run --project src/StudentFeeLedger.Api
```

**Frontend** (dev server on <http://localhost:5173>):

```powershell
cd frontend
npm install
npm run dev
```

On first start the backend creates the `student_fee_ledger` database (if the Postgres user may create databases) and
applies the SQL migration. No manual database step is needed.

Production build of the UI: `npm run build` (output in `frontend/dist`), preview with `npm run preview`.

### Configuration (environment variables)

| Variable               | Default                                                                                   | Meaning                                                            |
|------------------------|-------------------------------------------------------------------------------------------|--------------------------------------------------------------------|
| `POSTGRES_CONNECTION`  | `Host=localhost;Port=5432;Database=student_fee_ledger;Username=postgres;Password=postgres` | Npgsql connection string (`ConnectionStrings__Postgres` also works) |
| `REDIS_CONNECTION`     | `localhost:6379`                                                                          | Redis endpoint; set to an empty string to run without the cache    |
| `CORS_ORIGINS`         | `http://localhost:5173,http://127.0.0.1:5173,http://localhost:4173,http://localhost:3000`  | Comma separated browser origins, or `*`                            |
| `ASPNETCORE_URLS`      | `http://localhost:8080`                                                                   | Listen address                                                     |
| `VITE_API_BASE_URL`    | `http://localhost:8080`                                                                   | Frontend -> backend URL (build time, e.g. `frontend/.env.local`)   |
| `API_BASE_URL`         | -                                                                                         | Frontend runtime override (Docker image, or `public/config.js`)    |

Examples:

```powershell
$env:POSTGRES_CONNECTION = "Host=db.internal;Database=fees;Username=app;Password=secret"
$env:REDIS_CONNECTION    = "redis.internal:6379"
dotnet run --project backend/src/StudentFeeLedger.Api
```

```powershell
"VITE_API_BASE_URL=https://fees-api.example.com" | Out-File frontend/.env.local -Encoding ascii
```

### First use

1. **Setup** -> create a branch, then a program with its courses and fees.
2. Pick your branch in the dropdown (top right). Payments are recorded under that branch.
3. **Admission** -> admit a student (courses, discount %). The saved course-wise fee, discount and payable are shown.
4. **Students** -> open a student -> **Collect payment** to take money, **Reverse** to undo a mistake.
5. **Daily collection** -> pick a date to see the branch's collection report. **Due report** -> bonus report.

## 2. Tests

```powershell
# Backend unit tests (no database needed; integration tests are reported as skipped)
dotnet test backend

# Backend unit + integration tests against a real PostgreSQL (the test database is created automatically)
$env:TEST_POSTGRES_CONNECTION = "Host=localhost;Port=5432;Database=student_fee_ledger_test;Username=postgres;Password=postgres;Maximum Pool Size=100"
dotnet test backend

# Frontend unit tests
cd frontend; npm test
```

The integration suite (`IntegrationTests.cs`) covers: half-up discount rounding, frozen fees after a fee change,
overpayment (422), **40 concurrent payments racing for a 1,000 taka due**, gapless/unique receipt numbers under
concurrency (two branches, valid and rejected requests mixed), one-shot reversal under concurrency, idempotent
double-submit, report day rules (payments by `receivedAt`, reversals by reversal day, original branch, Dhaka day boundary),
search, the due report, and the database's append-only guard on `payments`.

## 3. Load test (bonus)

```powershell
node loadtest/load-test.mjs
# options: API_URL, PAYMENTS (3000), CONCURRENCY (64), STUDENTS (150), BRANCHES (3)
```

It creates its own data, then fires concurrent payments, an overpayment race and a reversal race, and **asserts the
invariants** (no overpayment, receipt numbers unique and gapless per branch, exactly one reversal). Exit code is
non-zero if any invariant breaks.

Result on a development laptop (Windows 11, API + PostgreSQL 16 + Redis + the load generator **all on the same machine**,
Debug build, defaults above):

| Measure                                  | Result                                              |
|------------------------------------------|-----------------------------------------------------|
| 3,000 payments, 64 in flight             | 3,000 x `201`, **~600 requests/s** over 4.98 s      |
| Latency p50 / p95 / p99                  | 56 ms / 405 ms / 937 ms                             |
| Receipt numbers (3 branches x 1,000)     | all unique, `1..1000` per branch, no gap            |
| 100 cashiers pay 100 each, due is 1,000  | exactly 10 accepted, 90 x `422`, due = 0            |
| 50 clients reverse the same payment      | exactly one `201`, 49 x `409`                       |

The same race was also run against **two API instances** sharing one database (requests alternated between ports 8080 and
8081): 20 of 200 payments accepted for a 2,000 taka due, receipts contiguous. Throughput is bounded by one row lock per
branch (the receipt counter) and one per student; see `DECISIONS.md`.

## 4. API

JSON over HTTP, camelCase. Errors are `application/problem+json` with `status`, `title`, `detail`, a machine-readable
`code` and a `traceId`. Money is whole taka (integers). All instants are UTC ISO-8601; "day" always means a Bangladesh day.

| #  | Method & path                                      | Purpose                                                  | Notable responses                       |
|----|----------------------------------------------------|----------------------------------------------------------|------------------------------------------|
| 1  | `POST /branches`                                   | Create a branch (gets a 3-digit code, 100-999)           | 201, 409 duplicate name                  |
| 2  | `GET /branches`                                    | All branches                                             |                                          |
| 3  | `POST /programs`                                   | Create a program with its courses and fees               | 201, 400, 409 duplicate name             |
| 4  | `GET /programs`                                    | All programs with courses and current fees               |                                          |
| 5  | `PATCH /courses/{courseId}`                        | Change a course fee (future admissions only)             | 200, 404                                 |
| 6  | `POST /students`                                   | Admit a student (course ids, discountPercent)            | 201 with the full course-wise breakdown |
| 7  | `GET /students?q=&hasDue=&branchId=&programId=&limit=&offset=` | Students with totals and due; search by name/mobile | `X-Total-Count` header                   |
| 8  | `GET /students/{studentId}`                        | Full ledger: courses, payments, reversals, due           | 404                                      |
| 9  | `POST /students/{studentId}/payments`              | Take a payment `{branchId, amount, receivedAt?}`         | 201, 422 above due / future time        |
| 10 | `POST /payments/{paymentId}/reversal`              | Reverse a payment `{reason}`                             | 201, **409** already reversed            |
| 11 | `GET /branches/{branchId}/collections?date=YYYY-MM-DD` | Daily collection report (Dhaka day)                  | defaults to today in Dhaka               |
| +  | `GET /branches/{branchId}/due-report`              | Bonus: due of every student of a branch, by program      |                                          |
| +  | `GET /health`                                      | Database and cache status                                |                                          |

`POST /students`, `/payments` and `/reversal` accept an optional `Idempotency-Key` header: repeating a request with the
same key returns the original result (`200`) instead of creating a second record. The UI sends one automatically.

Example:

```powershell
curl -X POST http://localhost:8080/students/<id>/payments -H "Content-Type: application/json" `
     -d '{"branchId":"<branch-id>","amount":5000,"receivedAt":"2026-12-05T14:30:00+06:00"}'
```

`receivedAt` must carry a UTC offset (`Z` or `+06:00`) and cannot be in the future.

## 5. Notes on the UI

- No login: the cashier picks the branch in the header dropdown (remembered in the browser).
- Everything is shown in Bangladesh time (Asia/Dhaka) whatever the computer's time zone; the optional "received at"
  input is also interpreted as Bangladesh time.
- "Collect payment", "Reverse", admission and the setup forms ignore a second click while a request is in flight, and also send an
  idempotency key, so a double click, a retry after a network blip, or a slow response can never create a second payment.
- Every error (amount above due, invalid input, server unreachable, ...) is shown in plain English next to the action;
  unexpected rendering errors are caught by an error boundary instead of a blank page.
- A printable receipt is available after each payment (browser print dialog).

See [DECISIONS.md](DECISIONS.md) for the assumptions, trade-offs and what would change in production, and
[AI_USAGE.md](AI_USAGE.md) for how AI tooling was used.
