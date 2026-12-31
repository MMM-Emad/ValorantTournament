import { api, API_URL } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { ChatChannel, ChatMessage } from '../types'
import { compressImage } from '../lib/imageUpload'

type ChatResponse = {
  isSuccess: boolean
  message: string
  messages: ChatMessage[]
  hasMore: boolean
  channels: ChatChannel[]
}
type SendResponse = { isSuccess: boolean; message: string; sent: ChatMessage }

export const CHAT_HUB_URL = `${API_URL}/hubs/match-chat`

// teamId picks the room: omitted is the shared room, a team id is that
// team's private admin chat. The response also lists the private channels
// this user may open, so the tabs come from the server, not a guess.
// beforeId pages backwards from the oldest message held; omitted is the
// latest page, and hasMore says whether an older page exists.
export async function getChat(matchId: number, teamId?: number | null, beforeId?: number) {
  const params = new URLSearchParams()
  if (teamId) params.set('teamId', String(teamId))
  if (beforeId) params.set('beforeId', String(beforeId))
  const query = params.toString() ? `?${params.toString()}` : ''
  const { data } = await api.get<ApiEnvelope<ChatResponse>>(`/api/match/${matchId}/chat${query}`)
  return {
    messages: data.data.messages,
    hasMore: data.data.hasMore ?? false,
    channels: data.data.channels ?? [],
  }
}

export async function sendChat(
  matchId: number,
  body: string,
  image?: File | null,
  teamId?: number | null,
) {
  const form = new FormData()
  if (body.trim()) form.append('body', body.trim())
  if (image) form.append('image', await compressImage(image))
  if (teamId) form.append('teamId', String(teamId))
  const { data } = await api.post<ApiEnvelope<SendResponse>>(`/api/match/${matchId}/chat`, form)
  return data.data.sent
}
