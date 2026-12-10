import { del, get, patch, post, put } from './http'
import type { Tournament, TournamentList, TournamentResult } from '../types'

export async function listTournaments(status?: string): Promise<Tournament[]> {
  const result = await get<TournamentList>('/api/tournament', status ? { status } : undefined)
  return result?.tournaments ?? []
}

export async function getTournament(id: number): Promise<Tournament | null> {
  const result = await get<TournamentResult>(`/api/tournament/${id}`)
  return result?.tournament ?? null
}

export async function getTournamentBySlug(slug: string): Promise<Tournament | null> {
  const result = await get<TournamentResult>(`/api/tournament/slug/${slug}`)
  return result?.tournament ?? null
}

export type TournamentInput = {
  name: string
  slug?: string
  hasLowerBracket: boolean
  registrationOpenAt: string
  registrationCloseAt: string
}

export async function createTournament(payload: TournamentInput): Promise<Tournament | null> {
  const result = await post<TournamentResult>('/api/tournament', payload)
  return result?.tournament ?? null
}

export async function updateTournament(id: number, payload: Omit<TournamentInput, 'slug'>) {
  return put<unknown>(`/api/tournament/${id}`, payload)
}

export async function setTournamentStatus(id: number, status: string) {
  return patch<unknown>(`/api/tournament/${id}/status`, { status })
}

export async function deleteTournament(id: number) {
  return del<unknown>(`/api/tournament/${id}`)
}