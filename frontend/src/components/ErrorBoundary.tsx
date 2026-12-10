import { RefreshCcw } from 'lucide-react'
import { Component, type ReactNode } from 'react'
import { Alert, Button } from './ui'

/** Last line of defence: an unexpected render error shows a message instead of a blank page. */
export class ErrorBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  componentDidCatch(error: unknown) {
    console.error('UI error', error)
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <div className="container" style={{ maxWidth: 640 }}>
        <Alert
          kind="error"
          title="This page cannot be shown"
          action={<Button size="sm" variant="secondary" icon={<RefreshCcw size={15} />} onClick={() => window.location.reload()}>Reload</Button>}
        >
          Something unexpected went wrong. None of your data was lost. Reload the page and try again.
        </Alert>
      </div>
    )
  }
}
