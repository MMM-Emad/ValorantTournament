import axios from 'axios'
import { session, tokenStore } from './session'

export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5002'

export const api = axios.create({
  baseURL: API_URL,
  withCredentials: true,
})

api.interceptors.request.use(async (config) => {
  let token = tokenStore.get()
  // After a reload the profile is restored but the access token is not: it is
  // memory-only now. Exchange the refresh cookie before the first signed-in
  // call instead of sending it bare and eating a 401.
  if (!token && session.get() && !String(config.url ?? '').includes('/api/auth/')) {
    token = await refreshAccessToken()
  }
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

type RetryableConfig = { _retry?: boolean } & Record<string, unknown>

// One refresh at a time, shared by every request that 401s while it runs. Without
// this, a page firing several calls with an expired token sent several refreshes
// with the same cookie; each rotation revoked the previous token, so all but one
// came back inactive and the session was torn down under a signed-in user.
let refreshInFlight: Promise<string | null> | null = null

async function requestRefresh(): Promise<string | null> {
  try {
    const { data } = await axios.post(
      `${API_URL}/api/auth/refresh-token`,
      {},
      // The server requires this header on the cookie-only endpoints: a plain
      // cross-site form cannot send it, which is what stops logout CSRF.
      { withCredentials: true, headers: { 'X-Requested-With': 'XMLHttpRequest' } },
    )
    const token = data?.data?.token as string | undefined
    if (!token) return null
    session.updateToken(token)
    return token
  } catch {
    return null
  }
}

export function refreshAccessToken(): Promise<string | null> {
  refreshInFlight ??= (async () => {
    try {
      const token = await requestRefresh()
      if (token) return token

      // Another tab may have rotated the shared cookie a moment ago: this tab
      // presented the old token and was refused, but the new cookie has landed
      // by now, so one retry signs this tab back in instead of out.
      await new Promise((resolve) => setTimeout(resolve, 500))
      return await requestRefresh()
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
    const isAuthCall = url.includes('/api/auth/')

    // One silent refresh with the HttpOnly cookie before giving up on the session.
    if (error.response?.status === 401 && original && !original._retry && !isAuthCall) {
      original._retry = true
      const token = await refreshAccessToken()
      if (token) {
        const headers = (original.headers ?? {}) as Record<string, string>
        original.headers = { ...headers, Authorization: `Bearer ${token}` }
        return api(original as never)
      }
    }

    // The session is over only when a signed-in call still 401s after the refresh.
    // A guest hitting a protected endpoint, or a failed sign-in attempt, is not a
    // session ending and must not bounce the page to /login.
    if (error.response?.status === 401 && !isAuthCall && session.get()) {
      session.clear()
      if (!window.location.pathname.startsWith('/login')) {
        const from = window.location.pathname + window.location.search
        window.location.href = `/login?from=${encodeURIComponent(from)}`
      }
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
    if (error.code === 'ERR_NETWORK') return 'Cannot reach the API. Is it running?'
    return error.message
  }
  // ApiError from the api modules already carries the server's message.
  if (error instanceof Error && error.message) return error.message
  return 'Something went wrong.'
}