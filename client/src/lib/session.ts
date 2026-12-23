import type { AuthUser } from '../types'
import { tokenStore } from './api'

const USER_KEY = 'vt.user'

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

export const session = {
  get(): AuthUser | null {
    const user = read()
    if (!user) return null
    // An expired access token is not a logged-out session. It lives ten minutes now, and the API
    // client refreshes it silently on the first 401 with the HttpOnly cookie. Only a refresh that
    // fails ends the session, which the interceptor already handles.
    return user
  },
  set(user: AuthUser) {
    localStorage.setItem(USER_KEY, JSON.stringify(user))
    tokenStore.set(user.token)
  },
  clear() {
    localStorage.removeItem(USER_KEY)
    tokenStore.clear()
  },
  isAdmin(): boolean {
    return session.get()?.role === 'Admin'
  },
}