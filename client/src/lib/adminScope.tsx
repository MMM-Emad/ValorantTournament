import { createContext, useContext, useEffect, useMemo, useRef, useState } from 'react'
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

// One shared empty list: a fresh [] every render broke the useMemo below
// (and every consumer memo keyed on tournamentIds) on each render.
const EMPTY_IDS: number[] = []

const emptyScope: AdminScope = {
  isMainAdmin: false,
  tournamentIds: EMPTY_IDS,
  loaded: true,
  loadError: false,
  canManage: () => false,
  reload: () => undefined,
}

const AdminScopeContext = createContext<AdminScope>(emptyScope)

// Focus refreshes are throttled: alt-tabbing back from Discord or the game
// used to refetch on every single focus, for every signed-in player.
const FOCUS_REFRESH_MS = 45_000

type ScopeResult = {
  forUserId: string
  tournamentIds: number[]
  loadError: boolean
}

export function AdminScopeProvider({ children }: { children: ReactNode }) {
  const user = useSession()
  const userId = user?.id
  const isMainAdmin = user?.role === 'Admin'
  // The session flag says this account runs nothing, so the scope is known
  // empty without a managed-list call. Undefined is a session stored before
  // the flag existed: unknown, so it fetches as it always did. A grant
  // flips the flag on the next token refresh and the effect below fetches.
  const hasManaged = user?.hasManagedTournaments
  const knownNotAdmin = Boolean(userId) && !isMainAdmin && hasManaged === false
  // Loaded is derived, not a flag set in an effect: the first render after
  // sign-in used to read loaded=true with an empty list (the effect had not
  // run yet) and flash "403 Admins only" at tournament admins.
  const [result, setResult] = useState<ScopeResult | null>(null)
  const [version, setVersion] = useState(0)
  const resultRef = useRef<ScopeResult | null>(null)
  const lastAttemptRef = useRef(0)
  const forceNextRef = useRef(false)

  // Drop the previous account's scope the moment the identity changes
  // (logout, or another account in the same tab), instead of leaving it
  // sitting in state behind the forUserId guard. The same goes for a scope
  // the session now says is empty or a main admin no longer needs: keeping
  // it would resurrect stale ids if the flag or role flips back.
  if (result && (result.forUserId !== userId || isMainAdmin || knownNotAdmin)) {
    setResult(null)
  }

  useEffect(() => {
    let alive = true

    if (!userId || isMainAdmin || knownNotAdmin) {
      // Clear every latch before returning, not after: signing out used to
      // leave resultRef holding the empty scope, so the same account
      // signing back in after being made a tournament admin hit the
      // known-empty shortcut below with result still null and froze on
      // loaded=false, with no focus listener registered to recover.
      resultRef.current = null
      lastAttemptRef.current = 0
      forceNextRef.current = false
      return
    }

    if (resultRef.current && resultRef.current.forUserId !== userId) {
      resultRef.current = null
      lastAttemptRef.current = 0
      forceNextRef.current = false
    }

    const forced = forceNextRef.current
    forceNextRef.current = false
    const known = resultRef.current
    const knownEmpty =
      known?.forUserId === userId && !known.loadError && known.tournamentIds.length === 0
    // A regular player (scope checked, nothing granted) does not refetch on
    // focus at all; a manual reload still forces one. A granted admin keeps
    // the throttled focus refresh, so a revocation still lands. The session
    // flag saying otherwise overrides a stale empty result: it flipped
    // because a grant landed, and the empty cache must not veto the fetch.
    if (!forced && version > 0 && knownEmpty && hasManaged !== true) return

    lastAttemptRef.current = Date.now()
    // A tournament admin's own tournaments, straight from the API. Until it
    // lands the scope is unknown, and the pages wait instead of guessing. A
    // failed load is its own state with a retry, not a permanent 403.
    listManagedTournaments()
      .then((list) => {
        if (!alive) return
        const nextIds = list.map((t) => t.id)
        // An unchanged scope must keep its identity: a fresh tournamentIds
        // array on every throttled focus refresh changed canManage, and
        // MatchPage/VetoPage key their load (and chat connection) on it —
        // alt-tabbing back reloaded the match and wiped timing drafts
        // even though nothing was granted or revoked.
        const previous = resultRef.current
        if (
          previous?.forUserId === userId &&
          !previous.loadError &&
          previous.tournamentIds.length === nextIds.length &&
          previous.tournamentIds.every((id, index) => id === nextIds[index])
        ) {
          return
        }
        const next: ScopeResult = {
          forUserId: userId,
          tournamentIds: nextIds.length === 0 ? EMPTY_IDS : nextIds,
          loadError: false,
        }
        resultRef.current = next
        setResult(next)
      })
      .catch(() => {
        if (!alive) return
        // A transient failure during a refresh must not wipe a scope we
        // already know: that closed the admin page mid-edit on a network
        // blip. Only a first load with nothing known becomes loadError.
        const previous = resultRef.current
        if (previous?.forUserId === userId && !previous.loadError) return
        // Already in the loadError state: keep that result's identity too,
        // instead of handing consumers a fresh object for the same state.
        if (previous?.forUserId === userId && previous.loadError) return
        const next: ScopeResult = { forUserId: userId, tournamentIds: EMPTY_IDS, loadError: true }
        resultRef.current = next
        setResult(next)
      })

    const onFocus = () => {
      if (Date.now() - lastAttemptRef.current < FOCUS_REFRESH_MS) return
      const current = resultRef.current
      if (
        hasManaged !== true &&
        current?.forUserId === userId &&
        !current.loadError &&
        current.tournamentIds.length === 0
      ) {
        return
      }
      setVersion((v) => v + 1)
    }
    window.addEventListener('focus', onFocus)
    return () => {
      alive = false
      window.removeEventListener('focus', onFocus)
    }
  }, [userId, isMainAdmin, knownNotAdmin, hasManaged, version])

  const loaded =
    !userId || isMainAdmin || knownNotAdmin || result?.forUserId === userId
  const tournamentIds =
    !knownNotAdmin && result && result.forUserId === userId
      ? result.tournamentIds
      : EMPTY_IDS
  const loadError = Boolean(
    !knownNotAdmin && result && result.forUserId === userId && result.loadError,
  )

  const value = useMemo<AdminScope>(
    () => ({
      isMainAdmin,
      tournamentIds,
      loaded,
      loadError,
      canManage: (tournamentId) =>
        isMainAdmin ||
        (typeof tournamentId === 'number' && tournamentIds.includes(tournamentId)),
      reload: () => {
        forceNextRef.current = true
        setVersion((v) => v + 1)
      },
    }),
    [isMainAdmin, tournamentIds, loaded, loadError],
  )

  return <AdminScopeContext.Provider value={value}>{children}</AdminScopeContext.Provider>
}

export function useAdminScope(): AdminScope {
  return useContext(AdminScopeContext)
}
