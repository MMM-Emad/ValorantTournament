import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { MatchListResponse, MatchResponse, MatchResultLogListResponse } from '../types'

export async function listMatches(tournamentId: number) {
  const { data } = await api.get<ApiEnvelope<MatchListResponse>>(`/api/match/tournament/${tournamentId}`)
  return data.data.matches
}

export async function getMatch(id: number) {
  const { data } = await api.get<ApiEnvelope<MatchResponse>>(`/api/match/${id}`)
  return data.data
}

export async function setMatchTime(id: number, scheduledAt: string | null) {
  const { data } = await api.patch<ApiEnvelope<MatchResponse>>(`/api/match/${id}/time`, { scheduledAt })
  return data
}

export async function enterMapResult(id: number, mapNumber: number, teamAScore: number, teamBScore: number) {
  const { data } = await api.post<ApiEnvelope<MatchResponse>>(
    `/api/match/${id}/maps/${mapNumber}/result`,
    { teamAScore, teamBScore },
  )
  return data
}

export async function removeLastMapResult(id: number, mapNumber: number) {
  const { data } = await api.delete<ApiEnvelope<MatchResponse>>(
    `/api/match/${id}/maps/${mapNumber}/result`,
  )
  return data
}

export async function forfeitMatch(id: number, winnerTeamId: number) {
  const { data } = await api.post<ApiEnvelope<MatchResponse>>(`/api/match/${id}/forfeit`, { winnerTeamId })
  return data
}

export async function revertResult(id: number, reason?: string) {
  const { data } = await api.post<ApiEnvelope<MatchResponse>>(`/api/match/${id}/result/revert`, {
    reason: reason || null,
  })
  return data
}

export async function getResultLog(id: number) {
  const { data } = await api.get<ApiEnvelope<MatchResultLogListResponse>>(`/api/match/${id}/result-log`)
  return data.data.logs
}
