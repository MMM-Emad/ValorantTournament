import axios from 'axios'
import { onIdentityChange, session, tokenStore } from './session'

// Set at build time (vite.config.ts refuses a production build without
// it); the empty fallback means same-origin, never a baked-in localhost.
export const API_URL = import.meta.env.VITE_API_URL ?? ''

export const api = axios.create({
  baseURL: API_URL,
  withCredentials: true,
})

// Auth endpoints that must not trigger a refresh: they are how a session
// starts or ends. add-admin is deliberately NOT here: it is an authorized
// admin call that happens to live under /api/auth/, and skipping it meant
// a ten-minute-old token failed with no refresh.
const noRefreshPaths = [
  '/api/auth/login',
  '/api/auth/register',
  '/api/auth/refresh-token',
  '/api/auth/revoke-token',
  '/api/auth/forget-password',
  '/api/auth/reset-password',
]

function skipsRefresh(url: string) {
  return noRefreshPaths.some((path) => url.includes(path))
}

// Pages that need an account, for the session-ended bounce to /login.
// The match page itself is public (spectators watch it signed out), so
// only its veto sub-page counts: listing '/matches/' bounced a spectator
// whose long-dead session finally failed refresh off a public page.
function redirectToLoginIfProtected() {
  const { pathname } = window.location
  const protectedPath =
    ['/team', '/invites', '/profile', '/admin'].some((p) => pathname.startsWith(p)) ||
    /^\/matches\/[^/]+\/veto(?:\/|$)/.test(pathname)
  if (protectedPath && !pathname.startsWith('/login')) {
    const from = pathname + window.location.search
    window.location.href = `/login?from=${encodeURIComponent(from)}`
  }
}

api.interceptors.request.use(async (config) => {
  let token = tokenStore.get()
  // After a reload the profile is restored but the access token is not: it is
  // memory-only now. Exchange the refresh cookie before the first signed-in
  // call instead of sending it bare and eating a 401.
  if (!token && session.get() && !skipsRefresh(String(config.url ?? ''))) {
    token = await refreshAccessToken()
  }
  // Never attach a token when nobody is signed in: after another tab signs
  // out or switches account the memory token is cleared, and this guard is
  // the second lock on that door.
  if (token && session.get()) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

type RetryableConfig = { _retry?: boolean; _refreshed?: boolean } & Record<string, unknown>

// One refresh at a time, shared by every request that 401s while it runs. Without
// this, a page firing several calls with an expired token sent several refreshes
// with the same cookie; each rotation revoked the previous token, so all but one
// came back inactive and the session was torn down under a signed-in user.
let refreshInFlight: Promise<string | null> | null = null

// Why the last refresh failed: 'ended' is the server refusing the cookie
// (400/401, the session is really over); 'transient' is network trouble,
// 429 or 5xx, where signing the player out would punish a blip.
let lastRefreshFailure: 'ended' | 'transient' | null = null

async function requestRefresh(startedForId: string | undefined): Promise<string | null> {
  try {
    const { data } = await axios.post(
      `${API_URL}/api/auth/refresh-token`,
      {},
      // The server requires this header on the cookie-only endpoints: a plain
      // cross-site form cannot send it, which is what stops logout CSRF.
      { withCredentials: true, headers: { 'X-Requested-With': 'XMLHttpRequest' } },
    )
    const token = data?.data?.token as string | undefined
    // The account changed in another tab while this refresh was in flight:
    // the response just wrote the old account's cookie over the new one's,
    // so neither identity can be trusted here. Drop the session and make
    // the player sign in again instead of running as A while showing B.
    if (session.get()?.id !== startedForId || data?.data?.id !== startedForId) {
      lastRefreshFailure = 'ended'
      // Signed out in another tab while this refresh was in flight: the
      // response just set a fresh cookie the logout never revoked.
      // Kill it. (An account switch is different: the cookie may be the
      // new account's, so it is left alone and the clear below stands.)
      if (!session.get()) {
        void axios
          .post(
            `${API_URL}/api/auth/revoke-token`,
            {},
            { withCredentials: true, headers: { 'X-Requested-With': 'XMLHttpRequest' } },
          )
          .catch(() => undefined)
      }
      session.clear()
      // Only bounce from pages that need an account; a public page
      // simply continues as a guest.
      redirectToLoginIfProtected()
      return null
    }
    if (!token) {
      lastRefreshFailure = 'ended'
      return null
    }
    lastRefreshFailure = null
    // The refresh response carries the current profile: a role grant,
    // rename or email change since sign-in shows up here instead of
    // waiting for the next login.
    const fresh = data?.data as
      | {
          userName?: string
          email?: string
          role?: string
          expiresOn?: string
          hasManagedTournaments?: boolean
          pendingInvitesCount?: number
        }
      | undefined
    if (fresh) session.updateIdentity(fresh)
    session.updateToken(token)
    return token
  } catch (error) {
    const status = axios.isAxiosError(error) ? error.response?.status : undefined
    lastRefreshFailure = status === 400 || status === 401 ? 'ended' : 'transient'
    return null
  }
}

// Account whose refresh the server already refused for good: asking
// again on every public-page request only repeats the same 401s (and
// the retry delay) for a visitor whose cookie died days ago.
let refreshEndedForId: string | undefined

// A fresh sign-in (even the same account, in this tab or another) means
// a new cookie: the old refusal must not poison it, or the first token
// expiry after logging back in would log the player straight out again
// without ever asking the server.
onIdentityChange(() => {
  refreshEndedForId = undefined
  lastRefreshFailure = null
})

export function refreshAccessToken(): Promise<string | null> {
  const startedForId = session.get()?.id
  if (startedForId && startedForId === refreshEndedForId) return Promise.resolve(null)
  refreshInFlight ??= (async () => {
    try {
      const token = await requestRefresh(startedForId)
      if (token) {
        refreshEndedForId = undefined
        return token
      }

      // Another tab may have rotated the shared cookie a moment ago: this tab
      // presented the old token and was refused, but the new cookie has landed
      // by now, so one retry signs this tab back in instead of out.
      await new Promise((resolve) => setTimeout(resolve, 500))
      if (session.get()?.id !== startedForId) return null
      const retried = await requestRefresh(startedForId)
      if (!retried && lastRefreshFailure === 'ended') refreshEndedForId = startedForId
      return retried
    } finally {
      refreshInFlight = null
    }
  })()
  return refreshInFlight
}

api.interceptors.response.use(
  (response) => response,
  async (error) => {
    const original = error.config as RetryableConfig | undefined
    const url = String(original?.url ?? '')
    const isAuthCall = skipsRefresh(url)

    // One silent refresh with the HttpOnly cookie before giving up on the session.
    if (error.response?.status === 401 && original && !original._retry && !isAuthCall) {
      original._retry = true
      const token = await refreshAccessToken()
      if (token) {
        original._refreshed = true
        const headers = (original.headers ?? {}) as Record<string, string>
        original.headers = { ...headers, Authorization: `Bearer ${token}` }
        return api(original as never)
      }
    }

    // The session is over when a signed-in call still 401s after the
    // refresh was refused, or when even the fresh token 401s (deleted
    // account, stale claims). A network blip, a 429 or
    // a recycling server during refresh leaves the session standing; the
    // call simply fails and the next one retries. A guest hitting a
    // protected endpoint, or a failed sign-in attempt, is not a session
    // ending and must not bounce the page to /login.
    if (
      error.response?.status === 401 &&
      !isAuthCall &&
      session.get() &&
      (lastRefreshFailure === 'ended' || original?._refreshed)
    ) {
      session.clear()
      // Only bounce from pages that need an account. Landing on a public
      // page with a long-dead session just continues as a guest.
      redirectToLoginIfProtected()
    }

    return Promise.reject(error)
  },
)

export type ApiEnvelope<T> = {
  data: T
  message: string
  statusCode: number
  errors: string[]
  succeeded: boolean
}

export function errorMessage(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const payload = error.response?.data as { errors?: string[]; message?: string } | undefined
    if (payload?.errors?.length) return payload.errors.join(' / ')
    if (payload?.message) return payload.message
    if (error.code === 'ERR_NETWORK') return 'Could not reach the server. Check your connection and try again.'
    return error.message
  }
  // ApiError from the api modules already carries the server's message.
  if (error instanceof Error && error.message) return error.message
  return 'Something went wrong.'
}