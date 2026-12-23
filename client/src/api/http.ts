import axios from 'axios'
import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'

export class ApiError extends Error {
  status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

// A 404 means the thing really is not there. Anything else is a failure to
// load, and pages must not dress it up as an empty or not-found state.
export function isNotFound(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404
}

export function toApiError(error: unknown): ApiError {
  if (axios.isAxiosError(error)) {
    const status = error.response?.status ?? 0
    const payload = error.response?.data as { errors?: string[]; message?: string } | undefined
    const message =
      payload?.errors?.[0] ??
      payload?.message ??
      (error.code === 'ERR_NETWORK'
        ? 'Cannot reach the API. Is the backend running on http://localhost:5002?'
        : error.message)
    return new ApiError(message, status)
  }
  return new ApiError('Something went wrong.', 0)
}

export async function get<T>(url: string, params?: Record<string, unknown>): Promise<T> {
  try {
    const { data } = await api.get<ApiEnvelope<T>>(url, { params })
    return data.data
  } catch (error) {
    throw toApiError(error)
  }
}

export async function post<T>(url: string, body?: unknown): Promise<T> {
  try {
    const { data } = await api.post<ApiEnvelope<T>>(url, body)
    return data.data
  } catch (error) {
    throw toApiError(error)
  }
}

export async function put<T>(url: string, body?: unknown): Promise<T> {
  try {
    const { data } = await api.put<ApiEnvelope<T>>(url, body)
    return data.data
  } catch (error) {
    throw toApiError(error)
  }
}

export async function patch<T>(url: string, body?: unknown): Promise<T> {
  try {
    const { data } = await api.patch<ApiEnvelope<T>>(url, body)
    return data.data
  } catch (error) {
    throw toApiError(error)
  }
}

export async function del<T>(url: string): Promise<T> {
  try {
    const { data } = await api.delete<ApiEnvelope<T>>(url)
    return data.data
  } catch (error) {
    throw toApiError(error)
  }
}