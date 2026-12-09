import axios from 'axios'

export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5002'

export const api = axios.create({
  baseURL: API_URL,
  withCredentials: true,
})

const TOKEN_KEY = 'vt.token'
const USER_KEY = 'vt.user'

export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (token: string) => localStorage.setItem(TOKEN_KEY, token),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

export function clearSessionStorage() {
  localStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem(USER_KEY)
}

api.interceptors.request.use((config) => {
  const token = tokenStore.get()
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

type RetryableConfig = { _retry?: boolean } & Record<string, unknown>

api.interceptors.response.use(
  (response) => response,
  async (error) => {
    const original = error.config as RetryableConfig | undefined
    const url = String(original?.url ?? '')
    const isAuthCall = url.includes('/api/auth/')

    // One silent refresh with the HttpOnly cookie before giving up on the session.
    if (error.response?.status === 401 && original && !original._retry && !isAuthCall) {
      original._retry = true
      try {
        const { data } = await axios.post(
          `${API_URL}/api/auth/refresh-token`,
          {},
          { withCredentials: true },
        )
        const token = data?.data?.token as string | undefined
        if (token) {
          tokenStore.set(token)
          const headers = (original.headers ?? {}) as Record<string, string>
          original.headers = { ...headers, Authorization: `Bearer ${token}` }
          return api(original as never)
        }
      } catch {
        // fall through to the redirect below
      }
    }

    if (error.response?.status === 401) {
      clearSessionStorage()
      if (!window.location.pathname.startsWith('/login')) {
        window.location.href = '/login'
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
  return 'Something went wrong.'
}
