import { ArrowRight, BadgePercent, CheckCircle2, UserPlus } from 'lucide-react'
import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { NoBranchNotice } from '../components/Layout'
import { Alert, Button, Card, Empty, Field, LoadingBlock, PageHead, Stat } from '../components/ui'
import { useBranches } from '../context/BranchContext'
import { useToast } from '../context/ToastContext'
import { api, errorMessage } from '../lib/api'
import { percentToBasisPoints, previewTotals } from '../lib/discount'
import { formatTaka } from '../lib/format'
import type { StudentDetail } from '../lib/types'
import { newIdempotencyKey, useAsync } from '../lib/useAsync'

interface Errors {
  name?: string
  mobile?: string
  program?: string
  courses?: string
  discount?: string
}

const MOBILE_RE = /^01[3-9]\d{8}$/

function normaliseMobile(raw: string): string {
  let digits = raw.replace(/\D/g, '')
  if (digits.startsWith('880') && digits.length === 13) digits = digits.slice(2)
  return digits
}

export function AdmissionPage() {
  const { selected, branches, loading: branchesLoading } = useBranches()
  const toast = useToast()
  const programs = useAsync((signal) => api.programs(signal), [])

  const [name, setName] = useState('')
  const [mobile, setMobile] = useState('')
  const [programId, setProgramId] = useState('')
  const [courseIds, setCourseIds] = useState<string[]>([])
  const [discount, setDiscount] = useState('0')
  const [errors, setErrors] = useState<Errors>({})
  const [formError, setFormError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [result, setResult] = useState<StudentDetail>()
  const submitting = useRef(false)
  const idempotencyKey = useRef(newIdempotencyKey())

  const program = programs.data?.find((p) => p.id === programId)
  const chosen = useMemo(() => program?.courses.filter((c) => courseIds.includes(c.id)) ?? [], [program, courseIds])
  const totalFee = chosen.reduce((sum, c) => sum + c.fee, 0)
  const preview = previewTotals(totalFee, Number(discount === '' ? NaN : discount))

  // A key identifies one filled-in form. If anything the cashier typed changes, it becomes a different request.
  useEffect(() => {
    idempotencyKey.current = newIdempotencyKey()
  }, [name, mobile, programId, courseIds, discount, selected?.id])

  function toggleCourse(id: string) {
    setCourseIds((all) => (all.includes(id) ? all.filter((x) => x !== id) : [...all, id]))
  }

  function validate(): Errors {
    const e: Errors = {}
    if (name.trim().length < 2) e.name = 'Enter the student\'s name (at least 2 characters).'
    if (!MOBILE_RE.test(normaliseMobile(mobile))) e.mobile = 'Enter a valid mobile number, e.g. 01712345678.'
    if (!programId) e.program = 'Choose a program.'
    else if (courseIds.length === 0) e.courses = 'Choose at least one course.'
    if (discount.trim() === '' || percentToBasisPoints(Number(discount)) === null)
      e.discount = 'Discount must be between 0 and 100 with at most 2 decimal places.'
    return e
  }

  async function submit(ev: FormEvent) {
    ev.preventDefault()
    if (submitting.current) return
    setFormError(undefined)
    const found = validate()
    setErrors(found)
    if (Object.keys(found).length > 0) return
    if (!selected) return setFormError('Choose your branch from the dropdown at the top.')

    submitting.current = true
    setBusy(true)
    try {
      const saved = await api.enrol(
        { name: name.trim(), mobile: normaliseMobile(mobile), branchId: selected.id, programId, courseIds, discountPercent: Number(discount) },
        idempotencyKey.current,
      )
      setResult(saved)
      toast.success(`${saved.name} has been admitted.`)
    } catch (err) {
      setFormError(errorMessage(err))
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  function reset() {
    setResult(undefined)
    setName('')
    setMobile('')
    setCourseIds([])
    setDiscount('0')
    setErrors({})
    setFormError(undefined)
    idempotencyKey.current = newIdempotencyKey()
  }

  if (!branchesLoading && branches.length === 0) return <><PageHead title="Admission" /><NoBranchNotice /></>

  if (result) return <AdmissionResult student={result} onNew={reset} />

  return (
    <>
      <PageHead
        title="New admission"
        subtitle={selected ? `The student will be admitted at the "${selected.name}" branch.` : 'First choose a branch from the dropdown at the top.'}
      />
      {programs.loading && !programs.data ? (
        <div className="card"><LoadingBlock /></div>
      ) : programs.error ? (
        <Alert kind="error" action={<Button size="sm" variant="secondary" onClick={programs.reload}>Try again</Button>}>{programs.error}</Alert>
      ) : !programs.data?.length ? (
        <div className="card"><Empty icon={<UserPlus size={24} />} title="No programs yet" action={<Link className="btn btn-primary" to="/setup">Create a program in Setup</Link>}>You need at least one program before you can admit students.</Empty></div>
      ) : (
        <form onSubmit={submit} noValidate>
          <div className="grid cols-sidebar">
            <Card title="Student details" icon={<UserPlus size={17} />}>
              <div className="stack" style={{ gap: 20 }}>
                <div className="form-grid">
                  <Field label="Student name" required error={errors.name}>
                    {(id, d) => <input id={id} aria-describedby={d} className={`input ${errors.name ? 'invalid' : ''}`} value={name} onChange={(e) => setName(e.target.value)} placeholder="Full name" autoComplete="off" maxLength={120} />}
                  </Field>
                  <Field label="Mobile number" required error={errors.mobile} help="e.g. 01712345678">
                    {(id, d) => <input id={id} aria-describedby={d} className={`input num ${errors.mobile ? 'invalid' : ''}`} value={mobile} onChange={(e) => setMobile(e.target.value)} inputMode="tel" placeholder="01XXXXXXXXX" autoComplete="off" maxLength={18} />}
                  </Field>
                  <Field label="Program" required error={errors.program} className="full">
                    {(id, d) => (
                      <select id={id} aria-describedby={d} className={`select ${errors.program ? 'invalid' : ''}`} value={programId} onChange={(e) => { setProgramId(e.target.value); setCourseIds([]) }}>
                        <option value="">— Choose a program —</option>
                        {programs.data!.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
                      </select>
                    )}
                  </Field>
                </div>

                {program && (
                  <div className="field">
                    <span className="field-label">Courses (you can choose more than one)<span className="req">*</span></span>
                    <div className="check-list" role="group" aria-label="Course">
                      {program.courses.map((c) => (
                        <label key={c.id} className={`check-item ${courseIds.includes(c.id) ? 'checked' : ''}`}>
                          <input type="checkbox" checked={courseIds.includes(c.id)} onChange={() => toggleCourse(c.id)} />
                          <span className="name">{c.name}</span>
                          <span className="fee">{formatTaka(c.fee)}</span>
                        </label>
                      ))}
                    </div>
                    {errors.courses && <span className="error-text" role="alert">{errors.courses}</span>}
                  </div>
                )}

                <Field label="Discount (%)" error={errors.discount} help="e.g. 15 for students of a previous batch. At most 2 decimal places." className="" >
                  {(id, d) => (
                    <div className="input-group" style={{ maxWidth: 220 }}>
                      <input id={id} aria-describedby={d} className={`input num ${errors.discount ? 'invalid' : ''}`} style={{ paddingLeft: 12, paddingRight: 34 }} inputMode="decimal" value={discount} onChange={(e) => setDiscount(e.target.value.replace(/[^\d.]/g, ''))} />
                      <span className="suffix">%</span>
                    </div>
                  )}
                </Field>
              </div>
            </Card>

            <div className="stack" style={{ position: 'sticky', top: 84 }}>
              <Card title="Calculation (preview)" icon={<BadgePercent size={17} />}>
                {chosen.length === 0 ? (
                  <p className="muted">Choose courses to see the calculation here. After saving, the final figures from the server are shown.</p>
                ) : (
                  <div className="stack" style={{ gap: 10 }}>
                    <PreviewLine label="Total fee" value={formatTaka(totalFee)} />
                    <PreviewLine label={`Discount (${discount || 0}%)`} value={preview ? `− ${formatTaka(preview.discount)}` : '—'} tone="success" />
                    <hr style={{ border: 0, borderTop: '1px solid var(--border)', width: '100%' }} />
                    <PreviewLine label="Total payable" value={preview ? formatTaka(preview.payable) : '—'} strong />
                  </div>
                )}
              </Card>
              {formError && <Alert kind="error">{formError}</Alert>}
              <Button type="submit" size="lg" block loading={busy} icon={<CheckCircle2 size={19} />} disabled={!selected}>
                Save admission
              </Button>
            </div>
          </div>
        </form>
      )}
    </>
  )
}

function PreviewLine({ label, value, strong, tone }: { label: string; value: string; strong?: boolean; tone?: 'success' }) {
  return (
    <div className="row between">
      <span className={strong ? '' : 'muted'} style={strong ? { fontWeight: 700 } : undefined}>{label}</span>
      <span className="num" style={{ fontWeight: strong ? 800 : 600, fontSize: strong ? 20 : 15, color: tone === 'success' ? 'var(--success)' : undefined }}>{value}</span>
    </div>
  )
}

function AdmissionResult({ student, onNew }: { student: StudentDetail; onNew: () => void }) {
  return (
    <>
      <PageHead title="Admission complete" subtitle={`${student.name} · ${student.mobile} · ${student.programName}`}
        actions={<>
          <Button variant="secondary" onClick={onNew} icon={<UserPlus size={17} />}>Admit another student</Button>
          <Link className="btn btn-primary" to={`/students/${student.id}`}>Student details &amp; collect payment <ArrowRight size={17} /></Link>
        </>} />
      <Alert kind="success" title="Admission saved">These figures are now fixed. Even if a course fee changes later, nothing changes for this student.</Alert>
      <div className="stats" style={{ marginTop: 20 }}>
        <Stat label="Total fee" value={formatTaka(student.totalFee)} tone="neutral" />
        <Stat label={`Discount (${student.discountPercent}%)`} value={formatTaka(student.totalDiscount)} tone="success" />
        <Stat label="Total payable" value={formatTaka(student.totalPayable)} />
        <Stat label="Due" value={formatTaka(student.due)} tone="warning" hint="No money collected yet" />
      </div>
      <Card title="Course-wise breakdown" bodyClass="">
        <div className="table-wrap">
          <table className="table">
            <thead><tr><th>Course</th><th className="right">Fee</th><th className="right">Discount</th><th className="right">Payable</th></tr></thead>
            <tbody>
              {student.courses.map((c) => (
                <tr key={c.courseId}>
                  <td className="cell-main">{c.courseName}</td>
                  <td className="right num">{formatTaka(c.fee)}</td>
                  <td className="right num" style={{ color: 'var(--success)' }}>{c.discount ? `− ${formatTaka(c.discount)}` : '—'}</td>
                  <td className="right num"><strong>{formatTaka(c.payable)}</strong></td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr><td>Total</td><td className="right num">{formatTaka(student.totalFee)}</td><td className="right num">{formatTaka(student.totalDiscount)}</td><td className="right num">{formatTaka(student.totalPayable)}</td></tr>
            </tfoot>
          </table>
        </div>
      </Card>
    </>
  )
}
