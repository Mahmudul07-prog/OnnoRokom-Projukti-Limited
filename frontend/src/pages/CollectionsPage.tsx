import { ArrowLeftRight, CalendarDays, ChevronLeft, ChevronRight, Printer, RefreshCcw, Undo2, Wallet } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { NoBranchNotice } from '../components/Layout'
import { Alert, Button, Card, Empty, Field, LoadingBlock, PageHead, Stat } from '../components/ui'
import { useBranches } from '../context/BranchContext'
import { api } from '../lib/api'
import { formatDate, formatTaka, formatTime, shiftDate, todayInDhaka } from '../lib/format'
import { useAsync } from '../lib/useAsync'

export function CollectionsPage() {
  const { selected, branches, loading: branchesLoading } = useBranches()
  const [date, setDate] = useState(todayInDhaka())
  const today = todayInDhaka()

  const report = useAsync(
    (signal) => (selected && date ? api.collections(selected.id, date, signal) : Promise.resolve(undefined)),
    [selected?.id, date],
  )

  if (!branchesLoading && branches.length === 0) return <><PageHead title="Daily collection" /><NoBranchNotice /></>

  const r = report.data
  return (
    <>
      <PageHead
        title="Daily collection"
        subtitle={selected ? `"${selected.name}" branch · a "day" is a Bangladesh day (midnight to midnight, Asia/Dhaka).` : undefined}
        actions={
          <>
            <Button variant="secondary" size="sm" icon={<RefreshCcw size={15} />} onClick={report.reload} loading={report.loading && !!r}>Refresh</Button>
            <Button variant="secondary" size="sm" icon={<Printer size={15} />} onClick={() => window.print()}>Print</Button>
          </>
        }
      />

      <Card className="no-print" bodyClass="card-body row" >
        <Button variant="secondary" className="btn-icon" aria-label="Previous day" onClick={() => setDate((d) => shiftDate(d, -1))}><ChevronLeft size={18} /></Button>
        <Field label="Date" className="">
          {(id) => <input id={id} className="input" type="date" value={date} max={today} onChange={(e) => e.target.value && setDate(e.target.value)} style={{ width: 190 }} />}
        </Field>
        <Button variant="secondary" className="btn-icon" aria-label="Next day" disabled={date >= today} onClick={() => setDate((d) => shiftDate(d, 1))}><ChevronRight size={18} /></Button>
        {date !== today && <Button variant="ghost" size="sm" onClick={() => setDate(today)}>Back to today</Button>}
      </Card>

      <div style={{ height: 20 }} />

      {report.error ? (
        <Alert kind="error" action={<Button size="sm" variant="secondary" onClick={report.reload}>Try again</Button>}>{report.error}</Alert>
      ) : report.loading && !r ? (
        <div className="card"><LoadingBlock /></div>
      ) : r ? (
        <>
          <div className="stats" style={{ opacity: report.loading ? 0.6 : 1 }}>
            <Stat label="Total collected" icon={<Wallet size={14} />} value={formatTaka(r.totalCollected)} tone="success" hint={`${r.paymentCount} payments`} />
            <Stat label="Reverse" icon={<Undo2 size={14} />} value={r.totalReversed ? `− ${formatTaka(r.totalReversed)}` : formatTaka(0)} tone="danger" hint={`${r.reversalCount} reversals`} />
            <Stat label="Net (cash to match)" icon={<ArrowLeftRight size={14} />} value={formatTaka(r.netCollection)} hint={`${formatDate(`${r.date}T00:00:00+06:00`)} · Asia/Dhaka`} />
          </div>

          <div className="stack" style={{ gap: 20, opacity: report.loading ? 0.6 : 1 }}>
            <Card title="Payment" icon={<Wallet size={17} />} bodyClass="" actions={<span className="muted">by received time</span>}>
              {r.payments.length === 0 ? (
                <Empty icon={<CalendarDays size={24} />} title="No payments on this day">Pick another date.</Empty>
              ) : (
                <div className="table-wrap">
                  <table className="table">
                    <thead><tr><th>Receipt</th><th>Time</th><th>Student</th><th className="right">Amount</th></tr></thead>
                    <tbody>
                      {r.payments.map((p) => (
                        <tr key={p.paymentId}>
                          <td className="mono cell-main">{p.receiptNumber}</td>
                          <td className="nowrap">{formatTime(p.receivedAt)}</td>
                          <td><Link className="row-link cell-main" to={`/students/${p.studentId}`}>{p.studentName}</Link><div className="cell-sub num">{p.studentMobile}</div></td>
                          <td className="right num"><strong>{formatTaka(p.amount)}</strong></td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot><tr><td colSpan={3}>Total</td><td className="right num">{formatTaka(r.totalCollected)}</td></tr></tfoot>
                  </table>
                </div>
              )}
            </Card>

            <Card title="Reversal" icon={<Undo2 size={17} />} bodyClass="" actions={<span className="muted">counted on the day it was reversed</span>}>
              {r.reversals.length === 0 ? (
                <Empty icon={<Undo2 size={24} />} title="No reversals on this day" />
              ) : (
                <div className="table-wrap">
                  <table className="table">
                    <thead><tr><th>Receipt</th><th>Reversed at</th><th>Student</th><th>Reason</th><th className="right">Amount</th></tr></thead>
                    <tbody>
                      {r.reversals.map((v) => (
                        <tr key={v.reversalId}>
                          <td className="mono cell-main">{v.receiptNumber}</td>
                          <td className="nowrap">{formatTime(v.reversedAt)}</td>
                          <td><Link className="row-link cell-main" to={`/students/${v.studentId}`}>{v.studentName}</Link></td>
                          <td style={{ maxWidth: 280 }}>{v.reason}</td>
                          <td className="right num" style={{ color: 'var(--danger)' }}><strong>− {formatTaka(v.amount)}</strong></td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot><tr><td colSpan={4}>Total</td><td className="right num">− {formatTaka(r.totalReversed)}</td></tr></tfoot>
                  </table>
                </div>
              )}
            </Card>
          </div>
        </>
      ) : null}
    </>
  )
}
