import { AlertTriangle, CheckCircle2, Info, Loader2, X, XCircle } from 'lucide-react'
import { useEffect, useId, type ButtonHTMLAttributes, type ReactNode } from 'react'

// ───────── Button ─────────
interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger' | 'success' | 'outline-danger'
  size?: 'sm' | 'md' | 'lg'
  loading?: boolean
  block?: boolean
  icon?: ReactNode
}

export function Button({ variant = 'primary', size = 'md', loading, block, icon, children, className = '', disabled, ...rest }: ButtonProps) {
  const cls = ['btn', `btn-${variant}`, size !== 'md' ? `btn-${size}` : '', block ? 'btn-block' : '', className].filter(Boolean).join(' ')
  return (
    <button className={cls} disabled={disabled || loading} aria-busy={loading || undefined} {...rest}>
      {loading ? <span className={`spinner ${variant === 'secondary' || variant === 'ghost' || variant === 'outline-danger' ? 'dark' : ''}`} aria-hidden /> : icon}
      {children}
    </button>
  )
}

// ───────── Form field ─────────
interface FieldProps {
  label: string
  required?: boolean
  help?: ReactNode
  error?: string
  className?: string
  children: (id: string, describedBy: string | undefined) => ReactNode
}

export function Field({ label, required, help, error, className = '', children }: FieldProps) {
  const id = useId()
  const describedBy = error ? `${id}-err` : help ? `${id}-help` : undefined
  return (
    <div className={`field ${className}`}>
      <label htmlFor={id}>
        {label}
        {required && <span className="req" aria-hidden>*</span>}
      </label>
      {children(id, describedBy)}
      {error ? (
        <span className="error-text" id={`${id}-err`} role="alert">{error}</span>
      ) : help ? (
        <span className="help" id={`${id}-help`}>{help}</span>
      ) : null}
    </div>
  )
}

// ───────── Alerts ─────────
export function Alert({ kind = 'error', title, children, action }: { kind?: 'error' | 'warning' | 'info' | 'success'; title?: string; children?: ReactNode; action?: ReactNode }) {
  const Icon = { error: XCircle, warning: AlertTriangle, info: Info, success: CheckCircle2 }[kind]
  return (
    <div className={`alert alert-${kind}`} role={kind === 'error' ? 'alert' : 'status'}>
      <Icon size={19} className="alert-icon" aria-hidden />
      <div className="alert-body">
        {title && <strong>{title}</strong>}
        {children}
      </div>
      {action}
    </div>
  )
}

// ───────── Badge ─────────
export function Badge({ kind = 'neutral', children }: { kind?: 'success' | 'danger' | 'warning' | 'neutral' | 'primary'; children: ReactNode }) {
  return <span className={`badge badge-${kind}`}>{children}</span>
}

// ───────── Page head / stat / empty / loading ─────────
export function PageHead({ title, subtitle, actions, crumbs }: { title: string; subtitle?: string; actions?: ReactNode; crumbs?: ReactNode }) {
  return (
    <div className="page-head">
      <div>
        {crumbs && <div className="crumbs">{crumbs}</div>}
        <h1>{title}</h1>
        {subtitle && <p>{subtitle}</p>}
      </div>
      {actions && <div className="row">{actions}</div>}
    </div>
  )
}

export function Stat({ label, value, hint, tone = 'primary', icon }: { label: string; value: ReactNode; hint?: ReactNode; tone?: 'primary' | 'success' | 'danger' | 'warning' | 'neutral'; icon?: ReactNode }) {
  return (
    <div className={`stat ${tone === 'primary' ? '' : tone}`}>
      <div className="label">{icon}{label}</div>
      <div className="value">{value}</div>
      {hint && <div className="hint">{hint}</div>}
    </div>
  )
}

export function Empty({ icon, title, children, action }: { icon: ReactNode; title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="empty">
      <div className="empty-icon">{icon}</div>
      <h3>{title}</h3>
      {children && <p>{children}</p>}
      {action && <div style={{ marginTop: 16 }}>{action}</div>}
    </div>
  )
}

export function LoadingBlock({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="loading-block" role="status">
      <Loader2 size={20} className="spin-icon" style={{ animation: 'spin 0.8s linear infinite' }} />
      {label}
    </div>
  )
}

export function Card({ title, icon, actions, children, bodyClass = 'card-body', className = '' }: { title?: ReactNode; icon?: ReactNode; actions?: ReactNode; children: ReactNode; bodyClass?: string; className?: string }) {
  return (
    <section className={`card ${className}`}>
      {title && (
        <div className="card-head">
          <h2>
            {icon && <span className="icon-chip">{icon}</span>}
            {title}
          </h2>
          {actions}
        </div>
      )}
      <div className={bodyClass}>{children}</div>
    </section>
  )
}

// ───────── Modal ─────────
export function Modal({ title, onClose, children, footer, busy }: { title: string; onClose: () => void; children: ReactNode; footer?: ReactNode; busy?: boolean }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !busy) onClose()
    }
    document.addEventListener('keydown', onKey)
    const previous = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    return () => {
      document.removeEventListener('keydown', onKey)
      document.body.style.overflow = previous
    }
  }, [onClose, busy])

  return (
    <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && !busy && onClose()}>
      <div className="modal" role="dialog" aria-modal="true" aria-label={title}>
        <div className="modal-head">
          <h3>{title}</h3>
          <Button variant="ghost" size="sm" className="btn-icon" onClick={onClose} disabled={busy} aria-label="Close">
            <X size={18} />
          </Button>
        </div>
        <div className="modal-body">{children}</div>
        {footer && <div className="modal-foot">{footer}</div>}
      </div>
    </div>
  )
}
