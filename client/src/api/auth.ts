import { api, tokenStore } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { LoginResponse } from '../types'

export async function login(email: string, password: string) {
  const { data } = await api.post<ApiEnvelope<LoginResponse>>('/api/auth/login', { email, password })
  if (!data.data.isAuthenticated || !data.data.token) {
    throw new Error(data.data.message || 'Login failed.')
  }
  tokenStore.set(data.data.token)
  return data.data
}

export function logout() {
  tokenStore.clear()
}
