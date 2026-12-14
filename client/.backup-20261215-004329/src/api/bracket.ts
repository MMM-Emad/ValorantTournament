import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { BracketResponse, StandingsResponse } from '../types'

export async function getBracket(tournamentId: number) {
  const { data } = await api.get<ApiEnvelope<BracketResponse>>(`/api/bracket/${tournamentId}`)
  return data.data
}

export async function generateBracket(tournamentId: number, regenerate = false) {
  const { data } = await api.post<ApiEnvelope<BracketResponse>>(`/api/bracket/${tournamentId}/generate`, {
    regenerate,
  })
  return data
}

export async function publishBracket(tournamentId: number) {
  const { data } = await api.post<ApiEnvelope<BracketResponse>>(`/api/bracket/${tournamentId}/publish`)
  return data
}

export async function setRoundTime(roundId: number, scheduledAt: string | null) {
  const { data } = await api.patch<ApiEnvelope<BracketResponse>>(`/api/bracket/round/${roundId}/time`, {
    scheduledAt,
  })
  return data
}

export async function getStandings(tournamentId: number) {
  const { data } = await api.get<ApiEnvelope<StandingsResponse>>(`/api/bracket/${tournamentId}/standings`)
  return data.data.standings
}