import { useSyncExternalStore } from 'react'
import type { AuthUser } from '../types'

const USER_KEY = 'vt.user'
const TOKEN_KEY = 'vt.token'

export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (token: string) => localStorage.setItem(TOKEN_KEY, token),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

function read(): AuthUser | null {
  const raw = localStorage.getItem(USER_KEY)
  if (!raw) return null
  try {
    const parsed = JSON.parse(raw) as AuthUser
    return parsed?.token ? parsed : null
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
  if (event.key !== USER_KEY && event.key !== TOKEN_KEY) return
  current = read()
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
    current = user
    localStorage.setItem(USER_KEY, JSON.stringify(user))
    tokenStore.set(user.token)
    emit()
  },
  updateToken(token: string) {
    tokenStore.set(token)
    if (current && current.token !== token) {
      current = { ...current, token }
      localStorage.setItem(USER_KEY, JSON.stringify(current))
      emit()
    }
  },
  clear() {
    current = null
    localStorage.removeItem(USER_KEY)
    tokenStore.clear()
    emit()
  },
  isAdmin(): boolean {
    return current?.role === 'Admin'
  },
}

export function useSession(): AuthUser | null {
  return useSyncExternalStore(subscribe, session.get, session.get)
}
