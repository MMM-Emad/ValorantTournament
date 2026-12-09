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
  RegisterResult,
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
        ? 'Cannot reach the API. Is the backend running on http://localhost:5002?'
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

export async function login(email: string, password: string): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/login', { email, password })
  if (!result?.token) {
    throw new AuthError(result?.message || 'Login failed.', 400)
  }
  const user: AuthUser = {
    id: result.id,
    userName: result.userName,
    email: result.email,
    role: result.role,
    token: result.token,
    expiresOn: result.expiresOn,
  }
  session.set(user)
  return user
}

export async function register(payload: RegisterRequest): Promise<RegisterResult> {
  return post<RegisterResult>('/api/auth/register', payload)
}

export async function sendOtp(email: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/send-otp', { email })
}

export async function verifyOtp(email: string, otp: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/verify-otp', { email, otp })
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
  try {
    await api.post('/api/auth/revoke-token')
  } catch {
    // the cookie may already be gone; clearing the local session is what matters
  }
  session.clear()
}

export function isLoggedIn() {
  return Boolean(session.get())
}
