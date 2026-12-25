import { get, post, put } from './http'
import type { Profile, ProfileResult } from '../types'

export async function getProfile(): Promise<Profile> {
  return get<Profile>('/api/profile')
}

export async function updateProfile(userName: string, discordId: string, riotId: string) {
  return put<ProfileResult>('/api/profile', { userName, discordId, riotId })
}

export async function changeProfilePassword(currentPassword: string, newPassword: string) {
  return post<ProfileResult>('/api/profile/change-password', { currentPassword, newPassword })
}

export async function requestEmailChange(newEmail: string, currentPassword: string) {
  return post<ProfileResult>('/api/profile/email/request-change', { newEmail, currentPassword })
}

export async function confirmEmailChange(newEmail: string, otpCode: string) {
  return post<ProfileResult>('/api/profile/email/confirm', { newEmail, otpCode })
}
