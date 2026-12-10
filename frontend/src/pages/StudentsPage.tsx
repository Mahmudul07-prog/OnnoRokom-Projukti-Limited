import { ChevronLeft, ChevronRight, Search, UserPlus, Users } from 'lucide-react'
import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Alert, Badge, Button, Card, Empty, LoadingBlock, PageHead } from '../components/ui'
import { api } from '../lib/api'
import { formatDate, formatNumber, formatTaka } from '../lib/format'
import { useAsync, useDebounced } from '../lib/useAsync'

const PAGE_SIZE = 20
type DueFilter = 'all' | 'due' | 'clear'

export function StudentsPage() {
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState<DueFilter>('all')
  const [page, setPage] = useState(0)
  const q = useDebounced(search.trim(), 300)

  useEffect(() => setPage(0), [q, filter])

  const list = useAsync(
    (signal) =>
      api.students({ q: q || undefined, hasDue: filter === 'all' ? undefined : filter === 'due', limit: PAGE_SIZE, offset: page * PAGE_SIZE }, signal),
    [q, filter, page],
  )
  const total = list.data?.total ?? 0
  const pages = Math.max(1, Math.ceil(total / PAGE_SIZE))

  return (
    <>
      <PageHead
        title="Students"
        subtitle="Every student with their program, total payable, total paid and due. Search by name or mobile number."
        actions={<Link className="btn btn-primary" to="/admission"><UserPlus size={17} />New admission</Link>}
      />
      <Card bodyClass="" className="">
        <div className="card-body row" style={{ borderBottom: '1px solid var(--border)', paddingBottom: 18 }}>
          <div className="searchbox">
            <Search size={18} />
            <input className="input" type="search" placeholder="Search by name or mobile number…" value={search} onChange={(e) => setSearch(e.target.value)} aria-label="Search students" />
          </div>
          <div className="tabs" role="tablist" aria-label="Due filter">
            {([['all', 'All'], ['due', 'Has due'], ['clear', 'No due']] as [DueFilter, string][]).map(([key, label]) => (
              <button key={key} role="tab" aria-selected={filter === key} className={`tab ${filter === key ? 'active' : ''}`} onClick={() => setFilter(key)}>{label}</button>
            ))}
          </div>
        </div>

        {list.error ? (
          <div className="card-body"><Alert kind="error" action={<Button size="sm" variant="secondary" onClick={list.reload}>Try again</Button>}>{list.error}</Alert></div>
        ) : list.loading && !list.data ? (
          <LoadingBlock />
        ) : list.data && list.data.items.length === 0 ? (
          <Empty icon={<Users size={24} />} title={q || filter !== 'all' ? 'No students found' : 'No students yet'}
            action={!q && filter === 'all' ? <Link className="btn btn-primary" to="/admission">Admit the first student</Link> : undefined}>
            {q || filter !== 'all' ? 'Try a different name or number, or change the filter.' : 'Students appear here after admission.'}
          </Empty>
        ) : (
          <div className="table-wrap" style={{ opacity: list.loading ? 0.6 : 1, transition: 'opacity .15s' }}>
            <table className="table">
              <thead>
                <tr>
                  <th>Student</th><th>Program</th><th>Branch</th>
                  <th className="right">Total payable</th><th className="right">Total paid</th><th className="right">Due</th><th />
                </tr>
              </thead>
              <tbody>
                {list.data?.items.map((s) => (
                  <tr key={s.id} style={{ cursor: 'pointer' }} onClick={() => navigate(`/students/${s.id}`)}>
                    <td>
                      <Link className="row-link cell-main" to={`/students/${s.id}`} onClick={(e) => e.stopPropagation()}>{s.name}</Link>
                      <div className="cell-sub num">{s.mobile} · Admitted {formatDate(s.enrolledAt)}</div>
                    </td>
                    <td style={{ maxWidth: 260 }}>{s.programName}</td>
                    <td className="nowrap">{s.branchName}</td>
                    <td className="right num">{formatTaka(s.totalPayable)}</td>
                    <td className="right num">{formatTaka(s.totalPaid)}</td>
                    <td className="right num">
                      {s.due > 0 ? <Badge kind="warning">{formatTaka(s.due)}</Badge> : <Badge kind="success">Paid in full</Badge>}
                    </td>
                    <td className="right"><ChevronRight size={18} className="muted" /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        {list.data && list.data.total > 0 && (
          <div className="pager">
            <span className="muted">{formatNumber(total)} students · page {page + 1}/{pages}</span>
            <div className="row">
              <Button size="sm" variant="secondary" icon={<ChevronLeft size={15} />} disabled={page === 0 || list.loading} onClick={() => setPage((p) => p - 1)}>Previous</Button>
              <Button size="sm" variant="secondary" disabled={page + 1 >= pages || list.loading} onClick={() => setPage((p) => p + 1)}>Next <ChevronRight size={15} /></Button>
            </div>
          </div>
        )}
      </Card>
    </>
  )
}
