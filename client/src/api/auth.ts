import axios from 'axios'
import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import { session } from '../lib/session'
import type {
  AddAdminRequest,
  AuthUser,
  LoginResponse,
  OtpResult,
  RegisterRequest,
  ResetResult,
} from '../types'

export class AuthError extends Error {
  status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'AuthError'
    this.status = status
  }
}

function toAuthError(error: unknown): AuthError {
  if (axios.isAxiosError(error)) {
    const status = error.response?.status ?? 0
    const payload = error.response?.data as { errors?: string[]; message?: string } | undefined
    const message =
      payload?.errors?.[0] ??
      payload?.message ??
      (error.code === 'ERR_NETWORK'
        ? 'Could not reach the server. Check your connection and try again.'
        : error.message)
    return new AuthError(message, status)
  }
  return new AuthError('Something went wrong.', 0)
}

async function post<T>(url: string, body?: unknown): Promise<T> {
  try {
    const { data } = await api.post<ApiEnvelope<T>>(url, body)
    return data.data
  } catch (error) {
    throw toAuthError(error)
  }
}

function storeSession(result: LoginResponse): AuthUser {
  if (!result?.token) {
    throw new AuthError(result?.message || 'Sign in failed.', 400)
  }
  const user: AuthUser = {
    id: result.id,
    userName: result.userName,
    email: result.email,
    role: result.role,
    hasManagedTournaments: result.hasManagedTournaments,
    pendingInvitesCount: result.pendingInvitesCount,
    token: result.token,
    expiresOn: result.expiresOn,
  }
  session.set(user)
  return user
}

export async function login(email: string, password: string): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/login', { email, password })
  return storeSession(result)
}

// Registering signs the player in: the API returns the same session login does.
export async function register(payload: RegisterRequest): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/register', payload)
  return storeSession(result)
}

export async function forgotPassword(email: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/forget-password', { email })
}

export async function resetPassword(
  email: string,
  otpCode: string,
  newPassword: string,
): Promise<ResetResult> {
  return post<ResetResult>('/api/auth/reset-password', { email, otpCode, newPassword })
}

export async function addAdmin(payload: AddAdminRequest): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/add-admin', payload)
}

export async function logout() {
  const startedForId = session.get()?.id
  try {
    await api.post('/api/auth/revoke-token', null, {
      headers: { 'X-Requested-With': 'XMLHttpRequest' },
    })
  } catch {
    // the cookie may already be gone; clearing the local session is what matters
  }
  // Another tab may have signed a different account in while the revoke
  // was in flight; clearing now would sign that account out everywhere.
  if (session.get()?.id === startedForId) session.clear()
}

export function isLoggedIn() {
  return Boolean(session.get())
}