# Decisions, assumptions and trade-offs

The brief leaves several things open. Each decision below says what was chosen and why.

## 1. How money safety is guaranteed (the core of the design)

The requirements - never collect more than the due, gapless receipt numbers, one reversal per payment, several cashiers
and several app instances at once - are all enforced **inside PostgreSQL transactions**, not in application memory, so
they hold no matter how many instances run.

| Rule                                   | Mechanism                                                                                                                                      |
|----------------------------------------|------------------------------------------------------------------------------------------------------------------------------------------------|
| Never exceed due, even with races      | Every payment/reversal first runs `SELECT ... FOR UPDATE` on the **student row**. All money movement for one student is serialised across all instances; `due` is read only after the lock is held. |
| Gapless, never-repeating receipt numbers | A per-branch counter row (`receipt_counters`) is incremented with `UPDATE ... RETURNING` **in the same transaction** as the payment insert. If anything fails the transaction rolls back and the number is un-consumed. A unique index on `receipt_number` is the last safety net. |
| One reversal per payment               | Student lock + unique index on `payment_reversals(payment_id)`. A second attempt gets `409`.                                                   |
| Payments are never edited or deleted   | The API has no such endpoint, **and** `BEFORE UPDATE OR DELETE` triggers on `payments`, `payment_reversals`, `student_courses` raise an error, so even a stray SQL statement cannot rewrite the ledger. |
| No deadlocks                           | Fixed lock order everywhere: student row -> receipt counter row. Branch creation uses an advisory lock. `lock_timeout` (8 s) turns an unexpected wait into a clean `503 "please retry"` rather than a hang. |

**Why not PostgreSQL sequences for receipts?** A sequence value is consumed even when the transaction rolls back, which
creates exactly the gaps the audit rule forbids. **Why not `SERIALIZABLE` isolation?** Row locks give the same guarantee
for these two hot paths with predictable behaviour and no retry loops; Read Committed is enough because each statement runs
after the lock is held.

**Trade-off:** one counter row per branch means payments *within the same branch* are serialised for the (very short)
time between taking the number and commit. This is the price of gapless numbers. Measured on a laptop it still sustained
about 600 payments/second with everything on one machine (see README), far above "hundreds of payments in one minute".

## 2. Data model assumptions

- **A "student" row is one enrolment** (a person in one program at one branch). The same person joining a second
  program is a second record. The brief's `GET /students` ("their program") and one-program-per-admission imply this.
  Duplicate names/mobile numbers are allowed (siblings share phones); double submits are prevented with idempotency keys instead.
- **Fees are frozen at admission.** The course name, fee, discount and payable are copied into `student_courses`. Changing
  a course fee later (`PATCH /courses/{id}`) only affects future admissions, so an existing student's fee, discount, payable
  and due can never change. Course rows can therefore never be a source of drift.
- **Discount** applies to the *total* fee: `round_half_up(totalFee x percent / 100)`, computed with integers in basis points
  (no floating point). `87.5 -> 88`. Percent accepts 0-100 with at most 2 decimals; anything else is `400`.
- **Course-wise discount**: the brief asks to show discount per course but defines it on the total. The total discount is split
  across courses in proportion to fee using the largest-remainder method, so the per-course discounts always add up to the
  total to the taka and never exceed a course's fee (property-tested).
- **Receipt number** = 3-digit branch code + 7-digit serial = exactly 10 digits, e.g. `1000000001`. Branch codes are 100-999
  (never start with 0, so the number is 10 digits even if parsed as a number), assigned sequentially at creation. Limits: 900
  branches, 9,999,999 receipts per branch - both fail with a clear `422` rather than wrapping.
- **Which branch owns a payment?** The branch the cashier selected in the UI (sent as `branchId`), which may differ from the
  student's admission branch ("a student may pay at any branch"). The receipt prefix and the daily report follow the paying
  branch. A **reversal belongs to the original payment's branch**, as the brief states.
- **Mobile numbers** are normalised to the Bangladeshi 11-digit form (`+8801...`, `8801...`, spaces/dashes accepted).

## 3. Time

- **"Day" = Asia/Dhaka (UTC+6) day.** Implemented as a fixed +06:00 offset instead of a tz database lookup: Bangladesh has had
  no DST since 2009, and it removes a dependency on tzdata being installed in containers. If DST ever returned, `BangladeshTime` is
  the one place to change. All instants are stored as `timestamptz` (UTC); the server's own timezone is irrelevant.
- `receivedAt` is optional (defaults to "now"), must carry an explicit UTC offset (a bare local time is ambiguous and is
  rejected with `400`), and cannot be in the future (`422`).
- **The database clock is the time authority** (`clock_timestamp()`), not each app instance's clock, so skewed instances
  cannot disagree about "future" or about which day a reversal falls on.
- A backdated `receivedAt` is allowed (cashier entering yesterday's receipts), so a *past* day's report **can** change when
  such a payment is entered. That follows directly from "payments count on their receivedAt day". Reversing an old payment
  never changes an old report (it is counted on the reversal day). See "production" below for day-closing.
- The UI formats every date and time in `Asia/Dhaka` and interprets the optional time input as Dhaka time, independent of the
  cashier computer's timezone.

## 4. API behaviour

- Status codes: `400` malformed/invalid input, `404` unknown id, `409` already reversed / duplicate name, `422` business-rule
  violation (amount above due, future `receivedAt`), `503` transient (lock timeout, database down) with a "nothing was saved,
  retry" message. Error bodies are RFC 7807 problem JSON with a stable `code` the UI maps to friendly messages.
- **Idempotency.** `POST /students`, `/payments`, `/reversal` accept `Idempotency-Key`. A repeat returns the original result
  (`200`) - decided inside the same student lock, so concurrent duplicates are safe. This is what makes "double click" and
  "retry after a lost response" harmless; the UI additionally ignores clicks while a request is in flight.
- `amount`, `fee` must be whole numbers: `100.5` is `400` (not silently truncated). Amounts are capped at 10 billion as a sanity limit.
- A reversal reason is mandatory (3-500 chars). Reversing a payment of a fully-paid student simply raises due again; there
  is no rule against it, and the freed amount can be collected again under a **new** receipt number.
- `GET /students` is paginated (`limit` default 100, max 500, `X-Total-Count` header) so it stays fast with many students;
  the UI pages by 20. Extra endpoints beyond the brief: `GET /branches/{id}/due-report` (bonus) and `GET /health`.
- The daily report lists the payments and reversals of the day plus `totalCollected`, `totalReversed` and `netCollection`
  (the number a branch uses to match cash). A payment that was reversed later is **still listed as a payment on its own day**.

## 5. Redis

Redis caches **reference data only**: the branch list and the program/course list (`GET /branches`, `GET /programs`). They are
read on every screen, change rarely, and are identical for all users, so caching them offloads the database. Entries have a
5-minute TTL and are explicitly invalidated when a branch/program is created or a fee changes (visible to all instances
because Redis is shared).

Deliberately **not** cached: students, payments, due and reports. They are money-critical and change on every payment; a
stale value would be worse than a slower query. Redis is also never used for locking or counting - correctness lives in
PostgreSQL. Consequently, if Redis is down the API logs a warning and falls back to the database: slower, never wrong.
Setting `REDIS_CONNECTION` to empty disables it.

## 6. Technology choices

- **Dapper + Npgsql instead of EF Core** (the brief lets us pick): the important statements are `FOR UPDATE`, `UPDATE ...
  RETURNING`, lateral aggregates and advisory locks. Writing them as plain SQL keeps the locking visible and reviewable.
- **Schema by embedded SQL migrations** applied at startup under a PostgreSQL advisory lock (safe when several instances boot
  together, and waits for the database to come up). The database is created on first run so setup is "just run it".
- **React + TypeScript + Vite, plain CSS**: no UI framework dependency; a small design system (tokens, components) written
  for this app. The UI is entirely in English.
- **Frontend config**: `VITE_API_BASE_URL` at build time, plus a runtime `config.js` so a single Docker image can target any backend.

## 6b. Known limitations

- Docker files were written but **could not be executed on the development machine** (no Docker installed there). The backend
  and frontend were run directly against a real PostgreSQL 16 and Redis 5, including a two-instance run.
- No authentication (by the brief). The "branch dropdown" is trust-based.
- Receipt printing uses the browser print dialog; there is no PDF/thermal-printer integration.

## 7. What I would change for production

1. **Authentication, roles and audit identity.** Cashier/admin login, and store *who* took or reversed each payment. Reversal
   and fee changes should require an admin role (possibly maker-checker for large amounts).
2. **Day closing.** Let a branch "close" a day so backdated payments to a closed day need approval; this stops a signed-off
   daily report from changing. Add a cash-handover record.
3. **Immutable audit log / event stream** (outbox pattern) for payments and reversals, shipped to a write-once store.
4. **Capacity of receipt numbers** (7-digit serial, 3-digit branch code): alert before exhaustion, or move to a longer format
   with a fiscal-year segment.
5. **Operational hardening:** HTTPS and a reverse proxy, stricter CORS, rate limiting, health/readiness probes split from
   liveness, structured logging + OpenTelemetry traces/metrics, connection pool tuning, PgBouncer, backups with PITR.
6. **Migrations tooling** (DbUp/EF migrations or Flyway) with explicit down/rollback plans instead of the minimal runner.
7. **Scaling the hot path:** the per-branch counter is the throughput ceiling. If one branch ever needs thousands of payments
   per second, shard receipt series per counter/cashier desk (e.g. `branch + desk + serial`) while keeping each series gapless.
8. **Reporting:** read replica or materialised daily totals for large histories; pagination of the daily report lines;
   trigram index (`pg_trgm`) for name search at scale; CSV/PDF export.
9. **Idempotency keys** persisted with a TTL and request fingerprint (reject the same key with a different body).
10. **Tests in CI** with Testcontainers (PostgreSQL + Redis), plus a nightly invariant check (sum of receipts per branch is
    gapless; ledger totals equal student totals).
11. **Cache invalidation** via pub/sub if the cached data set grows; currently TTL + explicit delete is sufficient.
