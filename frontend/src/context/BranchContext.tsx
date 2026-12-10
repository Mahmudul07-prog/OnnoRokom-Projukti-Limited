import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, errorMessage } from '../lib/api'
import type { Branch } from '../lib/types'

interface BranchState {
  branches: Branch[]
  selected: Branch | undefined
  selectBranch: (id: string) => void
  loading: boolean
  error: string | undefined
  reload: () => Promise<Branch[]>
}

const STORAGE_KEY = 'fee-ledger.branch'
const BranchContext = createContext<BranchState | null>(null)

export function BranchProvider({ children }: { children: ReactNode }) {
  const [branches, setBranches] = useState<Branch[]>([])
  const [selectedId, setSelectedId] = useState<string | null>(() => localStorage.getItem(STORAGE_KEY))
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string>()

  const reload = useCallback(async () => {
    setLoading(true)
    try {
      const list = await api.branches()
      setBranches(list)
      setError(undefined)
      return list
    } catch (err) {
      setError(errorMessage(err))
      return []
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void reload()
  }, [reload])

  const selected = useMemo(
    () => branches.find((b) => b.id === selectedId) ?? branches[0],
    [branches, selectedId],
  )

  const selectBranch = useCallback((id: string) => {
    setSelectedId(id)
    localStorage.setItem(STORAGE_KEY, id)
  }, [])

  const value = useMemo(
    () => ({ branches, selected, selectBranch, loading, error, reload }),
    [branches, selected, selectBranch, loading, error, reload],
  )
  return <BranchContext.Provider value={value}>{children}</BranchContext.Provider>
}

export function useBranches(): BranchState {
  const ctx = useContext(BranchContext)
  if (!ctx) throw new Error('useBranches must be used inside BranchProvider')
  return ctx
}
