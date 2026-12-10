import { Navigate } from 'react-router-dom'
import { useBranches } from '../context/BranchContext'

/** First visit goes to Setup when nothing exists yet, otherwise straight to the cashier's most common task. */
export function HomeRedirect() {
  const { branches, loading } = useBranches()
  if (loading) return null
  return <Navigate to={branches.length === 0 ? '/setup' : '/students'} replace />
}
