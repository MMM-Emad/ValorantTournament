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
  canManage: (tournamentId: number | null | undefined) => boolean
  reload: () => void
}

const emptyScope: AdminScope = {
  isMainAdmin: false,
  tournamentIds: [],
  loaded: true,
  canManage: () => false,
  reload: () => undefined,
}

const AdminScopeContext = createContext<AdminScope>(emptyScope)

export function AdminScopeProvider({ children }: { children: ReactNode }) {
  const user = useSession()
  const userId = user?.id
  const isMainAdmin = user?.role === 'Admin'
  const [tournamentIds, setTournamentIds] = useState<number[]>([])
  const [loaded, setLoaded] = useState(false)
  const [version, setVersion] = useState(0)

  useEffect(() => {
    let alive = true

    if (!userId || isMainAdmin) {
      setTournamentIds([])
      setLoaded(true)
      return
    }

    // A tournament admin's own tournaments, straight from the API. Until it lands the
    // scope is unknown, and the pages wait instead of guessing.
    setLoaded(false)
    listManagedTournaments()
      .then((list) => {
        if (!alive) return
        setTournamentIds(list.map((t) => t.id))
        setLoaded(true)
      })
      .catch(() => {
        if (!alive) return
        setTournamentIds([])
        setLoaded(true)
      })

    return () => {
      alive = false
    }
  }, [userId, isMainAdmin, version])

  const value = useMemo<AdminScope>(
    () => ({
      isMainAdmin,
      tournamentIds,
      loaded,
      canManage: (tournamentId) =>
        isMainAdmin ||
        (typeof tournamentId === 'number' && tournamentIds.includes(tournamentId)),
      reload: () => setVersion((v) => v + 1),
    }),
    [isMainAdmin, tournamentIds, loaded],
  )

  return <AdminScopeContext.Provider value={value}>{children}</AdminScopeContext.Provider>
}

export function useAdminScope(): AdminScope {
  return useContext(AdminScopeContext)
}