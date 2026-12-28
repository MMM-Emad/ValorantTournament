import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { MapListResponse, MapResponse } from '../types'

const KEY = ['maps'] as const

export const mapsQuery = {
  queryKey: KEY,
  queryFn: async () => {
    const { data } = await api.get<ApiEnvelope<MapListResponse>>('/api/map')
    return data.data.maps
  },
}

export const activeMapsQuery = {
  queryKey: ['maps', 'active'] as const,
  queryFn: async () => {
    const { data } = await api.get<ApiEnvelope<MapListResponse>>('/api/map/active')
    return data.data.maps
  },
}

export async function createMap(name: string, imageUrl: string) {
  const { data } = await api.post<ApiEnvelope<MapResponse>>('/api/map', { name, imageUrl })
  return data
}

export async function setMapStatus(id: number, isActive: boolean) {
  const { data } = await api.patch<ApiEnvelope<MapResponse | null>>(`/api/map/${id}/status`, { isActive })
  return data
}

export async function updateMap(id: number, name: string, imageUrl: string) {
  const { data } = await api.put<ApiEnvelope<MapResponse>>(`/api/map/${id}`, { name, imageUrl })
  return data
}
