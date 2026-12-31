import { useSyncExternalStore } from 'react'
import type { AuthUser } from '../types'

const USER_KEY = 'vt.user'

// The access token lives in memory only. Persisting it put a bearer credential
// where any script on the page could read it; the HttpOnly refresh cookie is
// the durable half, and the API client silently exchanges it for a fresh
// access token after a reload. Only the profile is stored, without the token.
let memoryToken: string | null = null
localStorage.removeItem('vt.token')

export const tokenStore = {
  get: () => memoryToken,
  set: (token: string) => {
    memoryToken = token
  },
  clear: () => {
    memoryToken = null
  },
}

function read(): AuthUser | null {
  const raw = localStorage.getItem(USER_KEY)
  if (!raw) return null
  try {
    const parsed = JSON.parse(raw) as AuthUser
    return parsed?.id ? { ...parsed, token: memoryToken ?? '' } : null
  } catch {
    return null
  }
}

// The session is an external store, not a localStorage read during render: signing
// in, signing out and a silent token refresh all notify subscribers, so the layout,
// the route guards and the admin scope follow immediately instead of showing the
// previous state until a reload. The cached object keeps a stable identity between
// changes, which is what useSyncExternalStore requires of a snapshot.
let current: AuthUser | null = read()
const listeners = new Set<() => void>()
const identityListeners = new Set<() => void>()

// Fired when the signed-in account itself changes (sign in, sign out, or
// another tab doing either): cached data belongs to the previous account.
export function onIdentityChange(listener: () => void) {
  identityListeners.add(listener)
  return () => {
    identityListeners.delete(listener)
  }
}

function identityChanged(previousId: string | undefined) {
  if (previousId === current?.id) return
  // The in-memory token belongs to the previous account; never send it as
  // the new one. The next call refreshes from the shared cookie instead.
  tokenStore.clear()
  for (const listener of identityListeners) listener()
}

function emit() {
  for (const listener of listeners) listener()
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

// Another tab signing in or out writes the same keys; follow it here too.
window.addEventListener('storage', (event) => {
  // key === null is a full clear from another tab.
  if (event.key !== null && event.key !== USER_KEY) return
  const previousId = current?.id
  current = read()
  identityChanged(previousId)
  emit()
})

export const session = {
  get(): AuthUser | null {
    // An expired access token is not a logged-out session. It lives ten minutes now, and the API
    // client refreshes it silently on the first 401 with the HttpOnly cookie. Only a refresh that
    // fails ends the session, which the interceptor already handles.
    return current
  },
  set(user: AuthUser) {
    const previousId = current?.id
    current = user
    tokenStore.set(user.token)
    if (previousId !== user.id) {
      for (const listener of identityListeners) listener()
    }
    localStorage.setItem(USER_KEY, JSON.stringify({ ...user, token: '' }))
    emit()
  },
  // A profile edit can rename the account or move it to a new email. The stored
  // copy follows here so the nav shows the new name without a sign-out; the
  // access token still carries the old claims until the next silent refresh,
  // which nothing on screen reads.
  updateIdentity(identity: {
    userName?: string
    email?: string
    role?: string
    expiresOn?: string
    hasManagedTournaments?: boolean
    pendingInvitesCount?: number
  }) {
    if (!current) return
    // A silent refresh carries the same profile almost every time;
    // writing it anyway fired a storage event in every other tab on
    // each token rotation for no change at all. expiresOn is excluded:
    // it is new on every refresh, so comparing it defeated this guard,
    // and nothing in the client reads it.
    // The session flags ride along: a grant or a new invite since sign-in
    // flips one on the next refresh, and the scope provider and the invite
    // badge key off that change instead of polling for it.
    const changed = (
      ['userName', 'email', 'role', 'hasManagedTournaments', 'pendingInvitesCount'] as const
    ).some(
      (key) => identity[key] !== undefined && identity[key] !== current?.[key],
    )
    if (!changed) return
    current = { ...current, ...identity }
    localStorage.setItem(USER_KEY, JSON.stringify({ ...current, token: '' }))
    emit()
  },
  updateToken(token: string) {
    tokenStore.set(token)
    if (current && current.token !== token) {
      current = { ...current, token }
      emit()
    }
  },
  clear() {
    const previousId = current?.id
    current = null
    localStorage.removeItem(USER_KEY)
    tokenStore.clear()
    if (previousId) {
      for (const listener of identityListeners) listener()
    }
    emit()
  },
  isAdmin(): boolean {
    return current?.role === 'Admin'
  },
}

export function useSession(): AuthUser | null {
  return useSyncExternalStore(subscribe, session.get, session.get)
}
