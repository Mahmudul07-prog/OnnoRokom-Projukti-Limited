import { Building2, Check, GraduationCap, Layers, Pencil, Plus, Trash2, X } from 'lucide-react'
import { useRef, useState, type FormEvent } from 'react'
import { Alert, Button, Card, Empty, Field, LoadingBlock, PageHead } from '../components/ui'
import { useBranches } from '../context/BranchContext'
import { useToast } from '../context/ToastContext'
import { api, errorMessage } from '../lib/api'
import { formatDate, formatTaka } from '../lib/format'
import type { Course } from '../lib/types'
import { useAsync } from '../lib/useAsync'

export function SetupPage() {
  const [refreshKey, setRefreshKey] = useState(0)
  return (
    <>
      <PageHead title="Setup (admin)" subtitle="Create branches, create programs with their courses, and change course fees." />
      <div className="grid cols-2" style={{ alignItems: 'start' }}>
        <BranchSection />
        <ProgramForm onCreated={() => setRefreshKey((n) => n + 1)} />
      </div>
      <div style={{ marginTop: 20 }}>
        <ProgramList refreshKey={refreshKey} />
      </div>
    </>
  )
}

// ───────────────────────── Branches ─────────────────────────

function BranchSection() {
  const { branches, reload, loading, selectBranch } = useBranches()
  const toast = useToast()
  const [name, setName] = useState('')
  const [address, setAddress] = useState('')
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (submitting.current) return
    const trimmed = name.trim()
    if (trimmed.length < 2) return setError('Branch name must be at least 2 characters.')
    submitting.current = true
    setBusy(true)
    setError(undefined)
    try {
      const created = await api.createBranch(trimmed, address.trim())
      await reload()
      selectBranch(created.id)
      setName('')
      setAddress('')
      toast.success(`Branch "${created.name}" created (code ${created.code}).`)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  return (
    <Card title="Branch" icon={<Building2 size={17} />} bodyClass="">
      <form className="card-body stack" onSubmit={submit} noValidate>
        <div className="form-grid">
          <Field label="Branch name" required>
            {(id) => <input id={id} className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Dhaka - Farmgate" maxLength={100} />}
          </Field>
          <Field label="Address (optional)">
            {(id) => <input id={id} className="input" value={address} onChange={(e) => setAddress(e.target.value)} placeholder="e.g. Farmgate, Dhaka" maxLength={200} />}
          </Field>
        </div>
        {error && <Alert kind="error">{error}</Alert>}
        <div className="form-actions">
          <Button type="submit" loading={busy} icon={<Plus size={17} />}>Create branch</Button>
        </div>
      </form>
      <div className="table-wrap" style={{ borderTop: '1px solid var(--border)' }}>
        {loading && branches.length === 0 ? (
          <LoadingBlock />
        ) : branches.length === 0 ? (
          <Empty icon={<Building2 size={24} />} title="No branches">Create the first branch with the form above.</Empty>
        ) : (
          <table className="table">
            <thead>
              <tr><th>Branch</th><th>Receipt prefix</th><th>Created</th></tr>
            </thead>
            <tbody>
              {branches.map((b) => (
                <tr key={b.id}>
                  <td>
                    <div className="cell-main">{b.name}</div>
                    {b.address && <div className="cell-sub">{b.address}</div>}
                  </td>
                  <td className="mono">{b.code}•••••••</td>
                  <td className="nowrap muted">{formatDate(b.createdAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </Card>
  )
}

// ───────────────────────── Program form ─────────────────────────

interface CourseDraft {
  key: number
  name: string
  fee: string
}

function ProgramForm({ onCreated }: { onCreated: () => void }) {
  const toast = useToast()
  const nextKey = useRef(2)
  const [name, setName] = useState('')
  const [courses, setCourses] = useState<CourseDraft[]>([{ key: 1, name: '', fee: '' }])
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)

  const update = (key: number, patch: Partial<CourseDraft>) => setCourses((all) => all.map((c) => (c.key === key ? { ...c, ...patch } : c)))

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (submitting.current) return
    setError(undefined)
    if (name.trim().length < 2) return setError('Program name must be at least 2 characters.')
    const parsed: { name: string; fee: number }[] = []
    for (const [i, c] of courses.entries()) {
      if (!c.name.trim()) return setError(`Enter a name for course #${i + 1}.`)
      const fee = Number(c.fee)
      if (!c.fee || !Number.isInteger(fee) || fee <= 0) return setError(`The fee of "${c.name.trim()}" must be a whole number of taka greater than 0.`)
      parsed.push({ name: c.name.trim(), fee })
    }
    if (new Set(parsed.map((c) => c.name.toLowerCase())).size !== parsed.length) return setError('The same course is listed twice.')

    submitting.current = true
    setBusy(true)
    try {
      const created = await api.createProgram(name.trim(), parsed)
      toast.success(`Program "${created.name}" created (${created.courses.length} courses).`)
      setName('')
      setCourses([{ key: nextKey.current++, name: '', fee: '' }])
      onCreated()
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  return (
    <Card title="New program" icon={<GraduationCap size={17} />} bodyClass="">
      <form className="card-body stack" onSubmit={submit} noValidate>
        <Field label="Program name" required>
          {(id) => <input id={id} className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="Web Development - Spring 2027 Batch" maxLength={150} />}
        </Field>
        <div className="stack" style={{ gap: 10 }}>
          <span className="field-label">Courses and fees (taka)</span>
          {courses.map((c, i) => (
            <div className="course-row" key={c.key}>
              <input className="input" aria-label={`Course ${i + 1} name`} placeholder="e.g. Frontend" value={c.name} onChange={(e) => update(c.key, { name: e.target.value })} maxLength={150} />
              <div className="input-group">
                <span className="prefix">৳</span>
                <input className="input num" aria-label={`Course ${i + 1} fee`} inputMode="numeric" placeholder="fee" value={c.fee} onChange={(e) => update(c.key, { fee: e.target.value.replace(/[^\d]/g, '') })} />
              </div>
              <Button type="button" variant="ghost" className="btn-icon" aria-label="Remove this course" disabled={courses.length === 1} onClick={() => setCourses((all) => all.filter((x) => x.key !== c.key))}>
                <Trash2 size={17} />
              </Button>
            </div>
          ))}
          <div>
            <Button type="button" variant="secondary" size="sm" icon={<Plus size={15} />} onClick={() => setCourses((all) => [...all, { key: nextKey.current++, name: '', fee: '' }])}>
              Add another course
            </Button>
          </div>
        </div>
        {error && <Alert kind="error">{error}</Alert>}
        <div className="form-actions">
          <Button type="submit" loading={busy} icon={<Check size={17} />}>Create program</Button>
        </div>
      </form>
    </Card>
  )
}

// ───────────────────────── Program list with fee editing ─────────────────────────

function ProgramList({ refreshKey }: { refreshKey: number }) {
  const programs = useAsync((signal) => api.programs(signal), [refreshKey])

  return (
    <Card title="Programs and course fees" icon={<Layers size={17} />} bodyClass="">
      <div className="card-body" style={{ paddingBottom: 0 }}>
        <Alert kind="info">
          Changing a fee only applies to <strong style={{ display: 'inline' }}>new admissions</strong>. The fee, discount, payable and due of students who were already admitted never change.
        </Alert>
      </div>
      {programs.loading && !programs.data ? (
        <LoadingBlock />
      ) : programs.error ? (
        <div className="card-body"><Alert kind="error" action={<Button size="sm" variant="secondary" onClick={programs.reload}>Try again</Button>}>{programs.error}</Alert></div>
      ) : !programs.data?.length ? (
        <Empty icon={<GraduationCap size={24} />} title="No programs">Create the first program with the form above.</Empty>
      ) : (
        <div className="card-body stack" style={{ gap: 18 }}>
          {programs.data.map((p) => (
            <div key={p.id} className="card" style={{ boxShadow: 'none' }}>
              <div className="card-head" style={{ padding: '14px 18px' }}>
                <h3>{p.name}</h3>
                <span className="muted num">{p.courses.length} courses</span>
              </div>
              <div className="table-wrap">
                <table className="table">
                  <thead><tr><th>Course</th><th className="right">Current fee</th><th style={{ width: 1 }} /></tr></thead>
                  <tbody>
                    {p.courses.map((c) => <CourseFeeRow key={c.id} course={c} onSaved={programs.reload} />)}
                  </tbody>
                </table>
              </div>
            </div>
          ))}
        </div>
      )}
      <div style={{ height: 22 }} />
    </Card>
  )
}

function CourseFeeRow({ course, onSaved }: { course: Course; onSaved: () => void }) {
  const toast = useToast()
  const [editing, setEditing] = useState(false)
  const [value, setValue] = useState(String(course.fee))
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const submitting = useRef(false)

  async function save() {
    if (submitting.current) return
    const fee = Number(value)
    if (!value || !Number.isInteger(fee) || fee <= 0) return setError('Fee must be a whole number of taka greater than 0.')
    if (fee === course.fee) return setEditing(false)
    submitting.current = true
    setBusy(true)
    setError(undefined)
    try {
      await api.updateCourseFee(course.id, fee)
      toast.success(`Fee of "${course.name}" is now ${formatTaka(fee)}. Applies to new admissions only.`)
      setEditing(false)
      onSaved()
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      submitting.current = false
      setBusy(false)
    }
  }

  return (
    <tr>
      <td className="cell-main">{course.name}</td>
      <td className="right num">
        {editing ? (
          <div className="fee-edit" style={{ justifyContent: 'flex-end' }}>
            <input className="input num" autoFocus inputMode="numeric" value={value} aria-label={`${course.name} new fee`} onChange={(e) => setValue(e.target.value.replace(/[^\d]/g, ''))} onKeyDown={(e) => { if (e.key === 'Enter') void save(); if (e.key === 'Escape') setEditing(false) }} />
            <Button size="sm" variant="success" className="btn-icon" loading={busy} aria-label="Save" onClick={() => void save()}><Check size={16} /></Button>
            <Button size="sm" variant="secondary" className="btn-icon" disabled={busy} aria-label="Cancel" onClick={() => { setEditing(false); setValue(String(course.fee)); setError(undefined) }}><X size={16} /></Button>
          </div>
        ) : (
          <strong>{formatTaka(course.fee)}</strong>
        )}
        {error && <div className="error-text" style={{ color: 'var(--danger)', fontSize: 12.5, marginTop: 4 }}>{error}</div>}
      </td>
      <td className="right">
        {!editing && (
          <Button size="sm" variant="ghost" icon={<Pencil size={14} />} onClick={() => { setValue(String(course.fee)); setEditing(true) }}>Change fee</Button>
        )}
      </td>
    </tr>
  )
}

