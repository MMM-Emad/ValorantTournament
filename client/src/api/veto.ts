import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { VetoResponse } from '../types'

export async function getVeto(matchId: number) {
  const { data } = await api.get<ApiEnvelope<VetoResponse>>(`/api/veto/${matchId}`)
  return data.data
}

export async function startVeto(matchId: number) {
  const { data } = await api.post<ApiEnvelope<VetoResponse>>(`/api/veto/${matchId}/start`)
  return data
}

export async function actVeto(matchId: number, stepNumber: number, mapId: number, side?: 'Attack' | 'Defense') {
  const { data } = await api.post<ApiEnvelope<VetoResponse>>(`/api/veto/${matchId}/steps/${stepNumber}`, {
    mapId,
    side,
  })
  return data
}

export async function resetVeto(matchId: number) {
  const { data } = await api.post<ApiEnvelope<VetoResponse>>(`/api/veto/${matchId}/reset`)
  return data
}