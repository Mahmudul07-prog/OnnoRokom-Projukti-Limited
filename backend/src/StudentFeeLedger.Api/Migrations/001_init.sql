-- Student Fee & Due Ledger: initial schema.
-- All money is stored as whole taka (bigint). All instants are timestamptz (UTC).

CREATE TABLE branches (
    id          uuid        PRIMARY KEY,
    -- 3-digit branch code (100..999). It is the first 3 digits of every receipt number.
    code        integer     NOT NULL UNIQUE CHECK (code BETWEEN 100 AND 999),
    name        text        NOT NULL CHECK (length(btrim(name)) BETWEEN 2 AND 100),
    address     text        NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE UNIQUE INDEX ux_branches_name ON branches (lower(name));

-- Gapless per-branch receipt counter. Incremented inside the payment transaction,
-- so a rolled-back payment also rolls back its number (no gaps, no duplicates).
CREATE TABLE receipt_counters (
    branch_id   uuid   PRIMARY KEY REFERENCES branches (id),
    last_seq    bigint NOT NULL DEFAULT 0 CHECK (last_seq BETWEEN 0 AND 9999999)
);

CREATE TABLE programs (
    id          uuid        PRIMARY KEY,
    name        text        NOT NULL CHECK (length(btrim(name)) BETWEEN 2 AND 150),
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE UNIQUE INDEX ux_programs_name ON programs (lower(name));

CREATE TABLE courses (
    id          uuid        PRIMARY KEY,
    program_id  uuid        NOT NULL REFERENCES programs (id),
    name        text        NOT NULL CHECK (length(btrim(name)) BETWEEN 1 AND 150),
    fee         bigint      NOT NULL CHECK (fee > 0),
    position    integer     NOT NULL DEFAULT 0,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at  timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE UNIQUE INDEX ux_courses_program_name ON courses (program_id, lower(name));

-- A "student" row is one enrolment: a person enrolled in one program at one branch.
-- Fee / discount / payable are frozen at enrolment time (see student_courses).
CREATE TABLE students (
    id               uuid          PRIMARY KEY,
    name             text          NOT NULL CHECK (length(btrim(name)) BETWEEN 2 AND 120),
    mobile           text          NOT NULL CHECK (mobile ~ '^01[3-9][0-9]{8}$'),
    branch_id        uuid          NOT NULL REFERENCES branches (id),
    program_id       uuid          NOT NULL REFERENCES programs (id),
    discount_percent numeric(5, 2) NOT NULL CHECK (discount_percent BETWEEN 0 AND 100),
    total_fee        bigint        NOT NULL CHECK (total_fee >= 0),
    total_discount   bigint        NOT NULL CHECK (total_discount BETWEEN 0 AND total_fee),
    total_payable    bigint        NOT NULL CHECK (total_payable = total_fee - total_discount),
    idempotency_key  text          NULL,
    created_at       timestamptz   NOT NULL DEFAULT clock_timestamp()
);
CREATE UNIQUE INDEX ux_students_idempotency ON students (idempotency_key) WHERE idempotency_key IS NOT NULL;
CREATE INDEX ix_students_branch ON students (branch_id);
CREATE INDEX ix_students_program ON students (program_id);
CREATE INDEX ix_students_mobile ON students (mobile text_pattern_ops);
CREATE INDEX ix_students_created ON students (created_at DESC, id);

CREATE TABLE student_courses (
    student_id  uuid   NOT NULL REFERENCES students (id),
    course_id   uuid   NOT NULL REFERENCES courses (id),
    course_name text   NOT NULL,
    fee         bigint NOT NULL CHECK (fee > 0),
    discount    bigint NOT NULL CHECK (discount BETWEEN 0 AND fee),
    payable     bigint NOT NULL CHECK (payable = fee - discount),
    position    integer NOT NULL DEFAULT 0,
    PRIMARY KEY (student_id, course_id)
);

CREATE TABLE payments (
    id              uuid        PRIMARY KEY,
    student_id      uuid        NOT NULL REFERENCES students (id),
    branch_id       uuid        NOT NULL REFERENCES branches (id),
    receipt_number  varchar(10) NOT NULL CHECK (receipt_number ~ '^[1-9][0-9]{9}$'),
    amount          bigint      NOT NULL CHECK (amount > 0),
    received_at     timestamptz NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    idempotency_key text        NULL
);
CREATE UNIQUE INDEX ux_payments_receipt ON payments (receipt_number);
CREATE UNIQUE INDEX ux_payments_idempotency ON payments (student_id, idempotency_key) WHERE idempotency_key IS NOT NULL;
CREATE INDEX ix_payments_student ON payments (student_id);
CREATE INDEX ix_payments_branch_received ON payments (branch_id, received_at);

CREATE TABLE payment_reversals (
    id              uuid        PRIMARY KEY,
    payment_id      uuid        NOT NULL REFERENCES payments (id),
    -- Denormalised from the original payment: a reversal always belongs to the branch that took the money.
    branch_id       uuid        NOT NULL REFERENCES branches (id),
    reason          text        NOT NULL CHECK (length(btrim(reason)) BETWEEN 3 AND 500),
    reversed_at     timestamptz NOT NULL,
    idempotency_key text        NULL
);
-- A payment can be reversed at most once.
CREATE UNIQUE INDEX ux_reversals_payment ON payment_reversals (payment_id);
CREATE INDEX ix_reversals_branch_reversed ON payment_reversals (branch_id, reversed_at);

-- Defence in depth: ledger rows are append-only. Payments are never edited or deleted; mistakes are reversed.
CREATE FUNCTION forbid_ledger_mutation() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION '% on % is not allowed: ledger rows are append-only (reverse the payment instead)',
        TG_OP, TG_TABLE_NAME USING ERRCODE = 'restrict_violation';
END;
$$;

CREATE TRIGGER trg_payments_append_only
    BEFORE UPDATE OR DELETE ON payments
    FOR EACH ROW EXECUTE FUNCTION forbid_ledger_mutation();

CREATE TRIGGER trg_reversals_append_only
    BEFORE UPDATE OR DELETE ON payment_reversals
    FOR EACH ROW EXECUTE FUNCTION forbid_ledger_mutation();

CREATE TRIGGER trg_student_courses_append_only
    BEFORE UPDATE OR DELETE ON student_courses
    FOR EACH ROW EXECUTE FUNCTION forbid_ledger_mutation();
