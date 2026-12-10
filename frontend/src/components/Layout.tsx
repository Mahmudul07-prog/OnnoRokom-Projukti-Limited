import { BarChart3, Building2, CalendarDays, ClipboardList, MapPin, RefreshCcw, Settings2, UserPlus, Users, WifiOff } from 'lucide-react'
import { NavLink, Outlet } from 'react-router-dom'
import { useBranches } from '../context/BranchContext'
import { Button } from './ui'

const NAV = [
  { to: '/admission', label: 'Admission', icon: UserPlus },
  { to: '/students', label: 'Students', icon: Users },
  { to: '/collections', label: 'Daily collection', icon: CalendarDays },
  { to: '/due-report', label: 'Due report', icon: BarChart3 },
  { to: '/setup', label: 'Setup', icon: Settings2 },
]

export function Layout() {
  const { branches, selected, selectBranch, error, reload, loading } = useBranches()

  return (
    <>
      <header className="app-header">
        <div className="inner">
          <NavLink to="/" className="brand" aria-label="Fee Ledger home">
            <span className="brand-mark"><ClipboardList size={20} /></span>
            <span>
              Fee Ledger
              <small>Student Fee &amp; Due</small>
            </span>
          </NavLink>
          <nav className="nav" aria-label="Main">
            {NAV.map(({ to, label, icon: Icon }) => (
              <NavLink key={to} to={to} className={({ isActive }) => (isActive ? 'active' : '')}>
                <Icon size={17} />
                {label}
              </NavLink>
            ))}
          </nav>
          <div className="branch-picker">
            <label htmlFor="branch-select">
              <Building2 size={15} /> Your branch
            </label>
            <select
              id="branch-select"
              value={selected?.id ?? ''}
              onChange={(e) => selectBranch(e.target.value)}
              disabled={branches.length === 0}
              aria-label="Cashier branch"
            >
              {branches.length === 0 && <option value="">{loading ? 'Loading…' : 'No branches'}</option>}
              {branches.map((b) => (
                <option key={b.id} value={b.id}>
                  {b.name} · {b.code}
                </option>
              ))}
            </select>
          </div>
        </div>
      </header>

      {error && (
        <div className="server-banner" role="alert">
          <div className="inner">
            <WifiOff size={18} />
            <span style={{ flex: 1 }}>{error}</span>
            <Button size="sm" variant="secondary" icon={<RefreshCcw size={14} />} onClick={() => void reload()}>
              Try again
            </Button>
          </div>
        </div>
      )}

      <main className="container">
        <Outlet />
      </main>
    </>
  )
}

/** Shown on pages that need a branch when none exists yet. */
export function NoBranchNotice() {
  return (
    <div className="empty card">
      <div className="empty-icon"><MapPin size={26} /></div>
      <h3>No branch has been created yet</h3>
      <p>To get started, create at least one branch and one program in Setup.</p>
      <div style={{ marginTop: 16 }}>
        <NavLink to="/setup" className="btn btn-primary">Go to Setup</NavLink>
      </div>
    </div>
  )
}
