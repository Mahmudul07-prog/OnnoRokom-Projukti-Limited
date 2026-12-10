import { ArrowLeft, Banknote, Calendar, Check, Layers, Phone, Printer, ReceiptText, RotateCcw, Building2, GraduationCap } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Alert, Badge, Button, Card, Empty, Field, LoadingBlock, Modal, PageHead, Stat } from '../components/ui'
import { useBranches } from '../context/BranchContext'
import { useToast } from '../context/ToastContext'
import { api, ApiError, errorMessage } from '../lib/api'
import { dhakaInputToDate, dhakaInputToIso, formatDate, formatDateTime, formatNumber, formatTaka, nowInDhakaInput } from '../lib/format'
import { printReceipt } from '../lib/print'
import type { Payment, StudentDetail } from '../lib/types'
import { newIdempotencyKey, useAsync } from '../lib/useAsync'

export function StudentDetailPage() {
  const { studentId = '' } = useParams()
  const student = useAsync((signal) => api.student(studentId, signal), [studentId])
  const [lastReceipt, setLastReceipt] = useState<Payment>()
  const [reversing, setReversing] = useState<Payment>()

  useEffect(() => setLastReceipt(undefined), [studentId])

  if (student.loading && !student.data) return <div className="card"><LoadingBlock /></div>
  if (student.error && !student.data) {
    return (
      <>
        <Link to="/students" className="btn btn-ghost btn-sm" style={{ marginBottom: 14 }}><ArrowLeft size={16} />Students</Link>
        <Alert kind="error" action={<Button size="sm" variant="secondary" onClick={student.reload}>Try again</Button>}>{student.error}</Alert>
      </>
    )
  }
  const s = student.data!
  const paidPct = s.totalPayable > 0 ? Math.min(100, Math.round((s.totalPaid / s.totalPayable) * 100)) : 100

  return (
    <>
      <PageHead
        crumbs={<><Link to="/students">Students</Link> / <span>{s.name}</span></>}
        title={s.name}
        subtitle={undefined}
        actions={<Link to="/students" className="btn btn-secondary btn-sm"><ArrowLeft size={16} />Back</Link>}
      />
      <div className="meta-list" style={{ marginTop: -10, marginBottom: 20 }}>
        <span className="num"><Phone size={15} />{s.mobile}</span>
        <span><GraduationCap size={15} />{s.programName}</span>
        <span><Building2 size={15} />Admitted at: {s.branchName}</span>
        <span><Calendar size={15} />{formatDate(s.enrolledAt)}</span>
      </div>

      {student.error && <div style={{ marginBottom: 16 }}><Alert kind="error">{student.error}</Alert></div>}

      <div className="stats">
        <Stat label="Total fee" value={formatTaka(s.totalFee)} tone="neutral" />
        <Stat label={`Discount (${s.discountPercent}%)`} value={s.totalDiscount ? `− ${formatTaka(s.totalDiscount)}` : formatTaka(0)} tone="success" />
        <Stat label="Total payable" value={formatTaka(s.totalPayable)} />
        <Stat label="Total paid" value={formatTaka(s.totalPaid)} tone="success" hint={<div className="progress" style={{ marginTop: 8 }}><span style={{ width: `${paidPct}%` }} /></div>} />
        <Stat label="Due" value={formatTaka(s.due)} tone={s.due > 0 ? 'warning' : 'success'} hint={s.due === 0 ? 'Paid in full' : undefined} />
      </div>

      <div className="grid cols-sidebar">
        <div className="stack" style={{ gap: 20 }}>
          <Card title="Course-wise breakdown" icon={<Layers size={17} />} bodyClass="">
            <div className="table-wrap">
              <table className="table">
                <thead><tr><th>Course</th><th className="right">Fee</th><th className="right">Discount</th><th className="right">Payable</th></tr></thead>
                <tbody>
                  {s.courses.map((c) => (
                    <tr key={c.courseId}>
                      <td className="cell-main">{c.courseName}</td>
                      <td className="right num">{formatTaka(c.fee)}</td>
                      <td className="right num" style={{ color: 'var(--success)' }}>{c.discount ? `− ${formatTaka(c.discount)}` : '—'}</td>
                      <td className="right num"><strong>{formatTaka(c.payable)}</strong></td>
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr><td>Total</td><td className="right num">{formatTaka(s.totalFee)}</td><td className="right num">{formatTaka(s.totalDiscount)}</td><td className="right num">{formatTaka(s.totalPayable)}</td></tr>
                </tfoot>
              </table>
            </div>
          </Card>

          <Card title="Payments and reversals" icon={<ReceiptText size={17} />} bodyClass=""
            actions={<span className="muted num">{s.payments.length} payments · times in Bangladesh time</span>}>
            {s.payments.length === 0 ? (
              <Empty icon={<Banknote size={24} />} title="No payments yet">Use the "Collect payment" form on the right to take the first payment.</Empty>
            ) : (
              <div className="table-wrap">
                <table className="table">
                  <thead><tr><th>Receipt</th><th>Received at</th><th>Branch</th><th className="right">Amount</th><th>Status</th><th /></tr></thead>
                  <tbody>
                    {s.payments.map((p) => (
                      <tr key={p.id} className={p.reversal ? 'row-reversed' : ''}>
                        <td className="mono cell-main">{p.receiptNumber}</td>
                        <td className="nowrap">{formatDateTime(p.receivedAt)}</td>
                        <td>{p.branchName}</td>
                        <td className="right num"><strong className="amount">{formatTaka(p.amount)}</strong></td>
                        <td>
                          {p.reversal ? (
                            <div>
                              <Badge kind="danger">Reversed</Badge>
                              <div className="cell-sub" style={{ marginTop: 4, maxWidth: 240 }}>
                                {formatDateTime(p.reversal.reversedAt)} · Reason: {p.reversal.reason}
                              </div>
                            </div>
                          ) : <Badge kind="success">Valid</Badge>}
                        </td>
                        <td className="right nowrap">
                          {!p.reversal && (
                            <>
                              <Button size="sm" variant="ghost" className="btn-icon" aria-label={`Receipt ${p.receiptNumber} print`} onClick={() => printReceipt(p, s)}><Printer size={16} /></Button>
                              <Button size="sm" variant="outline-danger" icon={<RotateCcw size={14} />} onClick={() => setReversing(p)}>Reverse</Button>
                            </>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>
        </div>

        <div className="stack" style={{ position: 'sticky', top: 84 }}>
          <PaymentForm
            student={s}
            onPaid={(p) => { setLastReceipt(p); student.reload() }}
            onStale={student.reload}
          />
          {lastReceipt && lastReceipt.studentId === s.id && <ReceiptCard payment={lastReceipt} student={s} />}
        </div>
      </div>

      {reversing && (
        <ReverseModal
          payment={reversing}
          onClose={() => setReversing(undefined)}
          onDone={() => { setReversing(undefined); setLastReceipt(undefined); student.reload() }}
          onStale={() => student.reload()}
        />
      )}
    </>
  )
}

// ───────────────────────── Take payment ─────────────────────────

function PaymentForm({ student, onPaid, onStale }: { student: StudentDetail; onPaid: (p: Payment) => void; onStale: () => void }) {
  const { selected } = useBranches()
  const toast = useToast()
  const [amount, setAmount] = useState('')
  const [receivedAt, setReceivedAt] = useState('')
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)
  const key = useRef(newIdempotencyKey())

  // Same form contents => same key (so a retry or double click is recognised); changed contents => a new payment.
  useEffect(() => { key.current = newIdempotencyKey() }, [amount, receivedAt, selected?.id, student.id])

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (submitting.current) return // blocks a second click before React has re-rendered
    setError(undefined)

    const value = Number(amount)
    if (!amount || !Number.isInteger(value) || value <= 0) return setError('The amount must be a whole number greater than 0.')
    if (student.due <= 0) return setError('This student has no due left, so no more money can be collected.')
    if (value > student.due) return setError(`The amount is too high. This student's current due is ${formatTaka(student.due)}; you cannot collect more than that.`)
    if (!selected) return setError('Choose your branch from the dropdown at the top. The payment is recorded under that branch.')
    if (receivedAt && dhakaInputToDate(receivedAt).getTime() > Date.now()) return setError('The time of payment cannot be in the future.')

    submitting.current = true
    setBusy(true)
    try {
      const payment = await api.takePayment(
        student.id,
        { branchId: selected.id, amount: value, receivedAt: receivedAt ? dhakaInputToIso(receivedAt) : undefined },
        key.current,
      )
      toast.success(`${formatTaka(payment.amount)} received · Receipt ${payment.receiptNumber}`)
      setAmount('')
      setReceivedAt('')
      onPaid(payment)
    } catch (err) {
      setError(errorMessage(err))
      if (err instanceof ApiError && err.code === 'AMOUNT_EXCEEDS_DUE') onStale() // due changed elsewhere: refresh the figures
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  const fullyPaid = student.due <= 0

  return (
    <Card title="Collect payment" icon={<Banknote size={17} />}>
      <form className="stack" onSubmit={submit} noValidate>
        <div className="row between" style={{ background: 'var(--surface-2)', padding: '10px 14px', borderRadius: 10 }}>
          <span className="muted">Current due</span>
          <strong className="num" style={{ fontSize: 18 }}>{formatTaka(student.due)}</strong>
        </div>
        {fullyPaid ? (
          <Alert kind="success">This student has paid in full. No more money needs to be collected.</Alert>
        ) : (
          <>
            <Field label="Amount" required help={selected ? `The payment will be recorded under the "${selected.name}" branch.` : undefined}>
              {(id, d) => (
                <div className="input-group">
                  <span className="prefix">৳</span>
                  <input id={id} aria-describedby={d} className="input num" style={{ fontSize: 18, fontWeight: 600 }} inputMode="numeric" autoComplete="off" placeholder="0"
                    value={amount} onChange={(e) => setAmount(e.target.value.replace(/[^\d]/g, ''))} />
                </div>
              )}
            </Field>
            <div className="row" style={{ marginTop: -6 }}>
              <button type="button" className="link-btn" onClick={() => setAmount(String(student.due))}>Full due ({formatNumber(student.due)})</button>
              {student.due > 1 && <button type="button" className="link-btn" onClick={() => setAmount(String(Math.ceil(student.due / 2)))}>Half</button>}
            </div>
            <Field label="Time received (optional)" help="Leave empty to use the current time. Enter Bangladesh time.">
              {(id, d) => <input id={id} aria-describedby={d} className="input" type="datetime-local" max={nowInDhakaInput()} value={receivedAt} onChange={(e) => setReceivedAt(e.target.value)} />}
            </Field>
          </>
        )}
        {error && <Alert kind="error">{error}</Alert>}
        {!fullyPaid && (
          <Button type="submit" variant="success" size="lg" block loading={busy} icon={<Check size={19} />}>Collect payment</Button>
        )}
      </form>
    </Card>
  )
}

function ReceiptCard({ payment, student }: { payment: Payment; student: StudentDetail }) {
  return (
    <div className="receipt">
      <div className="row between">
        <Badge kind="success"><Check size={13} />Received</Badge>
        <Button size="sm" variant="secondary" icon={<Printer size={14} />} onClick={() => printReceipt(payment, student, payment.studentDueAfter)}>Print</Button>
      </div>
      <div className="receipt-no mono" style={{ marginTop: 10 }}>{payment.receiptNumber}</div>
      <dl>
        <dt>Amount</dt><dd className="num">{formatTaka(payment.amount)}</dd>
        <dt>Time</dt><dd>{formatDateTime(payment.receivedAt)}</dd>
        <dt>Branch</dt><dd>{payment.branchName}</dd>
        {payment.studentDueAfter !== undefined && <><dt>Due after</dt><dd className="num">{formatTaka(payment.studentDueAfter)}</dd></>}
      </dl>
    </div>
  )
}

// ───────────────────────── Reverse ─────────────────────────

function ReverseModal({ payment, onClose, onDone, onStale }: { payment: Payment; onClose: () => void; onDone: () => void; onStale: () => void }) {
  const toast = useToast()
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)
  const key = useRef(newIdempotencyKey())

  useEffect(() => { key.current = newIdempotencyKey() }, [reason])

  async function submit(e?: FormEvent) {
    e?.preventDefault()
    if (submitting.current) return
    if (reason.trim().length < 3) return setError('Enter a reason for the reversal (at least 3 characters).')
    submitting.current = true
    setBusy(true)
    setError(undefined)
    try {
      await api.reversePayment(payment.id, reason.trim(), key.current)
      toast.success(`Receipt ${payment.receiptNumber} has been reversed.`)
      onDone()
    } catch (err) {
      setError(errorMessage(err))
      if (err instanceof ApiError && err.code === 'ALREADY_REVERSED') onStale()
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  return (
    <Modal title="Reverse payment" onClose={onClose} busy={busy}
      footer={<>
        <Button variant="secondary" onClick={onClose} disabled={busy}>Cancel</Button>
        <Button variant="danger" loading={busy} icon={<RotateCcw size={16} />} onClick={() => void submit()}>Reverse payment</Button>
      </>}>
      <form onSubmit={submit} className="stack" noValidate>
        <Alert kind="warning">
          Receipt <strong style={{ display: 'inline' }} className="mono">{payment.receiptNumber}</strong> · {formatTaka(payment.amount)} ({formatDateTime(payment.receivedAt)})।
          Reversing removes this amount from the student's paid total and increases the due again. It cannot be undone, and nobody will ever get this receipt number again.
        </Alert>
        <Field label="Reason for reversal" required>
          {(id) => <textarea id={id} className="textarea" autoFocus value={reason} onChange={(e) => setReason(e.target.value)} placeholder="e.g. Recorded against the wrong student" maxLength={500} />}
        </Field>
        {error && <Alert kind="error">{error}</Alert>}
      </form>
    </Modal>
  )
}
