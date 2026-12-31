import { api } from '../lib/api'
import { del, get, patch, post, put, toApiError } from './http'
import type { ApiEnvelope } from '../lib/api'
import type { Tournament, TournamentList, TournamentResult } from '../types'
import { compressBanner } from '../lib/imageUpload'

export async function listTournaments(status?: string): Promise<Tournament[]> {
  const result = await get<TournamentList>('/api/tournament', status ? { status } : undefined)
  return result?.tournaments ?? []
}

// The one shared copy of the public list: Home, Tournaments and Support
// all read it through this query, so hopping between them reuses the
// cache (30s staleTime in main.tsx) instead of refetching per mount.
export const tournamentsQuery = {
  queryKey: ['tournaments', 'all'] as const,
  queryFn: () => listTournaments(),
}

// The admin area's list: every tournament for a main admin, only the ones this user
// runs for a tournament admin. The server decides which, never the browser.
export async function listManagedTournaments(): Promise<Tournament[]> {
  const result = await get<TournamentList>('/api/tournament/managed')
  return result?.tournaments ?? []
}

export async function getTournament(id: number): Promise<Tournament | null> {
  const result = await get<TournamentResult>(`/api/tournament/${id}`)
  return result?.tournament ?? null
}

export async function getTournamentBySlug(slug: string): Promise<Tournament | null> {
  const result = await get<TournamentResult>(`/api/tournament/slug/${encodeURIComponent(slug)}`)
  return result?.tournament ?? null
}

export type TournamentInput = {
  name: string
  slug?: string
  hasLowerBracket: boolean
  registrationOpenAt: string
  registrationCloseAt: string
  rules?: string | null
  discordInviteUrl?: string | null
}

export async function createTournament(payload: TournamentInput): Promise<Tournament | null> {
  const result = await post<TournamentResult>('/api/tournament', payload)
  return result?.tournament ?? null
}

export async function updateTournament(id: number, payload: Omit<TournamentInput, 'slug'>) {
  return put<unknown>(`/api/tournament/${id}`, payload)
}

// The tournament's own rules. The server locks them once registration closes,
// and only a main admin or this tournament's admin may save them.
export async function updateTournamentRules(id: number, rules: string) {
  const result = await put<TournamentResult>(`/api/tournament/${id}/rules`, { rules })
  return result?.tournament ?? null
}

// The tournament's Discord invite. Unlike the rules it stays editable at any
// time, so a dead link can be replaced mid-tournament. Empty clears it.
export async function updateTournamentDiscord(id: number, discordInviteUrl: string) {
  const result = await put<TournamentResult>(`/api/tournament/${id}/discord`, {
    discordInviteUrl,
  })
  return result?.tournament ?? null
}

export async function setTournamentStatus(id: number, status: string) {
  return patch<unknown>(`/api/tournament/${id}/status`, { status })
}

export async function deleteTournament(id: number) {
  return del<unknown>(`/api/tournament/${id}`)
}

// The banner is a file, so it goes up as multipart and comes back as the saved tournament.
export async function uploadTournamentBanner(
  id: number,
  file: File,
): Promise<Tournament | null> {
  const form = new FormData()
  form.append('banner', await compressBanner(file))

  try {
    const { data } = await api.post<ApiEnvelope<TournamentResult>>(
      `/api/tournament/${id}/banner`,
      form,
    )
    return data.data?.tournament ?? null
  } catch (error) {
    throw toApiError(error)
  }
}