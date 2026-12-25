import { createContext, useContext, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { listManagedTournaments } from '../api/tournaments'
import { useSession } from './session'

// What the signed-in user may run: everything if they are a main admin, otherwise
// only the tournaments they were given. The API is the authority; this only
// decides what the site shows, and a tournament admin's list comes from the API.
export type AdminScope = {
  isMainAdmin: boolean
  tournamentIds: number[]
  loaded: boolean
  loadError: boolean
  canManage: (tournamentId: number | null | undefined) => boolean
  reload: () => void
}

const emptyScope: AdminScope = {
  isMainAdmin: false,
  tournamentIds: [],
  loaded: true,
  loadError: false,
  canManage: () => false,
  reload: () => undefined,
}

const AdminScopeContext = createContext<AdminScope>(emptyScope)

export function AdminScopeProvider({ children }: { children: ReactNode }) {
  const user = useSession()
  const userId = user?.id
  const isMainAdmin = user?.role === 'Admin'
  // Loaded is derived, not a flag set in an effect: the first render after
  // sign-in used to read loaded=true with an empty list (the effect had not
  // run yet) and flash "403 Admins only" at tournament admins.
  const [result, setResult] = useState<{
    forUserId: string
    tournamentIds: number[]
    loadError: boolean
  } | null>(null)
  const [version, setVersion] = useState(0)

  useEffect(() => {
    let alive = true

    if (!userId || isMainAdmin) return

    // A tournament admin's own tournaments, straight from the API. Until it
    // lands the scope is unknown, and the pages wait instead of guessing. A
    // failed load is its own state with a retry, not a permanent 403.
    listManagedTournaments()
      .then((list) => {
        if (!alive) return
        setResult({ forUserId: userId, tournamentIds: list.map((t) => t.id), loadError: false })
      })
      .catch(() => {
        if (!alive) return
        setResult({ forUserId: userId, tournamentIds: [], loadError: true })
      })

    const onFocus = () => setVersion((v) => v + 1)
    window.addEventListener('focus', onFocus)
    return () => {
      alive = false
      window.removeEventListener('focus', onFocus)
    }
  }, [userId, isMainAdmin, version])

  const loaded = !userId || isMainAdmin || result?.forUserId === userId
  const tournamentIds =
    result && result.forUserId === userId ? result.tournamentIds : []
  const loadError = Boolean(result && result.forUserId === userId && result.loadError)

  const value = useMemo<AdminScope>(
    () => ({
      isMainAdmin,
      tournamentIds,
      loaded,
      loadError,
      canManage: (tournamentId) =>
        isMainAdmin ||
        (typeof tournamentId === 'number' && tournamentIds.includes(tournamentId)),
      reload: () => setVersion((v) => v + 1),
    }),
    [isMainAdmin, tournamentIds, loaded, loadError],
  )

  return <AdminScopeContext.Provider value={value}>{children}</AdminScopeContext.Provider>
}

export function useAdminScope(): AdminScope {
  return useContext(AdminScopeContext)
}