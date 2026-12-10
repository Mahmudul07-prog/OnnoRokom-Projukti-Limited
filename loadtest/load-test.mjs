#!/usr/bin/env node
/**
 * Load + correctness test for the Student Fee & Due Ledger API (no dependencies, Node 18+).
 *
 *   node loadtest/load-test.mjs                      # defaults
 *   API_URL=http://localhost:8080 PAYMENTS=5000 CONCURRENCY=100 node loadtest/load-test.mjs
 *
 * It creates its own branches/program/students (so it can run against any database), then:
 *   1. fires PAYMENTS payments at CONCURRENCY in parallel, spread over several students and branches
 *   2. hammers ONE student with more money than they owe, from many "cashiers" at once
 *   3. reverses one payment from many clients at once
 * and finally asserts the invariants that matter: no overpayment, gapless unique receipt numbers per branch,
 * exactly one reversal. Exit code is non-zero if any invariant is broken.
 */
const API = (process.env.API_URL ?? 'http://localhost:8080').replace(/\/$/, '')
const PAYMENTS = Number(process.env.PAYMENTS ?? 3000)
const CONCURRENCY = Number(process.env.CONCURRENCY ?? 64)
const STUDENTS = Number(process.env.STUDENTS ?? 150)
const BRANCHES = Number(process.env.BRANCHES ?? 3)
const RUN = Date.now().toString(36)

const json = { 'Content-Type': 'application/json' }
async function call(method, path, body, headers = {}) {
  const started = performance.now()
  const res = await fetch(API + path, { method, headers: { ...json, ...headers }, body: body ? JSON.stringify(body) : undefined })
  const ms = performance.now() - started
  const text = await res.text()
  return { status: res.status, body: text ? JSON.parse(text) : null, ms }
}
const must = async (p, what) => {
  const r = await p
  if (r.status >= 300) throw new Error(`${what} failed: ${r.status} ${JSON.stringify(r.body)}`)
  return r.body
}
const pct = (arr, p) => arr.length ? arr[Math.min(arr.length - 1, Math.floor((p / 100) * arr.length))] : 0
let failures = 0
const check = (ok, message) => { console.log(`${ok ? '  PASS' : '  FAIL'}  ${message}`); if (!ok) failures++ }

/** Runs `total` tasks with at most `limit` in flight. */
async function pool(total, limit, task) {
  let next = 0
  const results = new Array(total)
  await Promise.all(Array.from({ length: Math.min(limit, total) }, async () => {
    while (true) {
      const i = next++
      if (i >= total) return
      results[i] = await task(i)
    }
  }))
  return results
}

console.log(`Target ${API} | payments=${PAYMENTS} concurrency=${CONCURRENCY} students=${STUDENTS} branches=${BRANCHES}\n`)
await must(call('GET', '/health'), 'health')

// ---- setup ----
const branches = []
for (let i = 0; i < BRANCHES; i++) branches.push(await must(call('POST', '/branches', { name: `Load ${RUN} #${i + 1}` }), 'create branch'))
const program = await must(call('POST', '/programs', { name: `Load program ${RUN}`, courses: [{ name: 'Only course', fee: 1_000_000 }] }), 'create program')
const students = await pool(STUDENTS, 16, (i) =>
  must(call('POST', '/students', {
    name: `Load Student ${i}`, mobile: `017${String(10_000_000 + i).slice(-8)}`,
    branchId: branches[i % BRANCHES].id, programId: program.id, courseIds: [program.courses[0].id], discountPercent: 0,
  }), 'enrol'))
console.log(`Setup done: ${branches.length} branches, ${students.length} students (each owes ৳1,000,000).\n`)

// ---- 1. throughput ----
console.log('1) Concurrent payments')
const t0 = performance.now()
const results = await pool(PAYMENTS, CONCURRENCY, (i) =>
  call('POST', `/students/${students[i % students.length].id}/payments`,
    { branchId: branches[i % BRANCHES].id, amount: 100 }, { 'Idempotency-Key': `load-${RUN}-${i}` }))
const seconds = (performance.now() - t0) / 1000
const ok = results.filter((r) => r.status === 201)
const lat = results.map((r) => r.ms).sort((a, b) => a - b)
const byStatus = results.reduce((m, r) => ((m[r.status] = (m[r.status] ?? 0) + 1), m), {})
console.log(`  ${PAYMENTS} requests in ${seconds.toFixed(2)}s  ->  ${(PAYMENTS / seconds).toFixed(0)} req/s   statuses: ${JSON.stringify(byStatus)}`)
console.log(`  latency ms: p50=${pct(lat, 50).toFixed(1)}  p95=${pct(lat, 95).toFixed(1)}  p99=${pct(lat, 99).toFixed(1)}  max=${lat.at(-1).toFixed(1)}`)
check(ok.length === PAYMENTS, `all ${PAYMENTS} payments accepted (got ${ok.length})`)

const receipts = ok.map((r) => r.body.receiptNumber)
check(new Set(receipts).size === receipts.length, 'every receipt number is unique')
check(receipts.every((r) => /^[1-9]\d{9}$/.test(r)), 'every receipt number is exactly 10 digits')
for (const b of branches) {
  const serials = receipts.filter((r) => r.startsWith(String(b.code))).map((r) => Number(r.slice(3))).sort((x, y) => x - y)
  const gapless = serials.every((s, i) => s === i + 1)
  check(gapless && serials.length > 0, `branch ${b.code}: receipts 1..${serials.length} with no gap and no repeat`)
}

// ---- 2. overpayment race ----
console.log('\n2) Overpayment race (100 cashiers, ৳100 each, student owes ৳1,000)')
const small = await must(call('POST', '/programs', { name: `Race program ${RUN}`, courses: [{ name: 'Race', fee: 1000 }] }), 'program')
const racer = await must(call('POST', '/students', { name: 'Race Student', mobile: '01799999999', branchId: branches[0].id, programId: small.id, courseIds: [small.courses[0].id], discountPercent: 0 }), 'enrol')
const race = await Promise.all(Array.from({ length: 100 }, () => call('POST', `/students/${racer.id}/payments`, { branchId: branches[0].id, amount: 100 })))
const accepted = race.filter((r) => r.status === 201).length
const rejected = race.filter((r) => r.status === 422).length
const after = await must(call('GET', `/students/${racer.id}`), 'student')
check(accepted === 10 && rejected === 90, `exactly 10 accepted, 90 rejected with 422 (got ${accepted}/${rejected})`)
check(after.due === 0 && after.totalPaid === 1000, `due is exactly 0 and paid is ৳1,000 (due=${after.due}, paid=${after.totalPaid})`)

// ---- 3. reversal race ----
console.log('\n3) Reversal race (50 clients reverse the same payment)')
const target = after.payments[0]
const rev = await Promise.all(Array.from({ length: 50 }, () => call('POST', `/payments/${target.id}/reversal`, { reason: 'load test' })))
check(rev.filter((r) => r.status === 201).length === 1, 'exactly one 201 Created')
check(rev.filter((r) => r.status === 409).length === 49, '49 rejected with 409 Conflict')
const final = await must(call('GET', `/students/${racer.id}`), 'student')
check(final.due === 100, `due went up by exactly the reversed ৳100 (due=${final.due})`)

console.log(failures === 0 ? '\nAll invariants held.' : `\n${failures} check(s) FAILED.`)
process.exit(failures === 0 ? 0 : 1)
