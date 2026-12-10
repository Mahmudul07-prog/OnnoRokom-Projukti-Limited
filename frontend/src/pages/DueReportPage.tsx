import { BarChart3, Users } from 'lucide-react'
import { NoBranchNotice } from '../components/Layout'
import { Alert, Button, Card, Empty, LoadingBlock, PageHead, Stat } from '../components/ui'
import { useBranches } from '../context/BranchContext'
import { api } from '../lib/api'
import { formatNumber, formatTaka } from '../lib/format'
import { useAsync } from '../lib/useAsync'

export function DueReportPage() {
  const { selected, branches, loading: branchesLoading } = useBranches()
  const report = useAsync((signal) => (selected ? api.dueReport(selected.id, signal) : Promise.resolve(undefined)), [selected?.id])

  if (!branchesLoading && branches.length === 0) return <><PageHead title="Branch due report" /><NoBranchNotice /></>
  const r = report.data

  return (
    <>
      <PageHead title="Branch due report" subtitle={selected ? `"${selected.name}" branch: total due of every student enrolled here, grouped by program.` : undefined} />
      {report.error ? (
        <Alert kind="error" action={<Button size="sm" variant="secondary" onClick={report.reload}>Try again</Button>}>{report.error}</Alert>
      ) : report.loading && !r ? (
        <div className="card"><LoadingBlock /></div>
      ) : r ? (
        <>
          <div className="stats">
            <Stat label="Student" icon={<Users size={14} />} value={formatNumber(r.studentCount)} tone="neutral" />
            <Stat label="Total payable" value={formatTaka(r.totalPayable)} />
            <Stat label="Total paid" value={formatTaka(r.totalPaid)} tone="success" />
            <Stat label="Total due" value={formatTaka(r.totalDue)} tone={r.totalDue > 0 ? 'warning' : 'success'} />
          </div>
          <Card title="Due by program" icon={<BarChart3 size={17} />} bodyClass="">
            {r.programs.length === 0 ? (
              <Empty icon={<Users size={24} />} title="No student has been enrolled at this branch yet" />
            ) : (
              <div className="table-wrap">
                <table className="table">
                  <thead><tr><th>Program</th><th className="right">Student</th><th className="right">Payable</th><th className="right">Paid</th><th className="right">Due</th></tr></thead>
                  <tbody>
                    {r.programs.map((p) => (
                      <tr key={p.programId}>
                        <td className="cell-main">{p.programName}</td>
                        <td className="right num">{formatNumber(p.studentCount)}</td>
                        <td className="right num">{formatTaka(p.totalPayable)}</td>
                        <td className="right num">{formatTaka(p.totalPaid)}</td>
                        <td className="right num"><strong>{formatTaka(p.totalDue)}</strong></td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot><tr><td>Total</td><td className="right num">{formatNumber(r.studentCount)}</td><td className="right num">{formatTaka(r.totalPayable)}</td><td className="right num">{formatTaka(r.totalPaid)}</td><td className="right num">{formatTaka(r.totalDue)}</td></tr></tfoot>
                </table>
              </div>
            )}
          </Card>
        </>
      ) : null}
    </>
  )
}
