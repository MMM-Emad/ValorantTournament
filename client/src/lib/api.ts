import axios from 'axios'

export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5002'

export const api = axios.create({
  baseURL: API_URL,
  withCredentials: true,
})

const TOKEN_KEY = 'vt.token'

export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (token: string) => localStorage.setItem(TOKEN_KEY, token),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

api.interceptors.request.use((config) => {
  const token = tokenStore.get()
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

api.interceptors.response.use(
  (response) => response,
  (error) => {
    if (error.response?.status === 401) {
      tokenStore.clear()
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
    if (payload?.errors?.length) return payload.errors.join(' Â· ')
    if (payload?.message) return payload.message
    if (error.code === 'ERR_NETWORK') return 'Cannot reach the API. Is it running?'
    return error.message
  }
  return 'Something went wrong.'
}
