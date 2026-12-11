import { api, API_URL } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { ChatMessage } from '../types'

type ChatResponse = { isSuccess: boolean; message: string; messages: ChatMessage[] }
type SendResponse = { isSuccess: boolean; message: string; sent: ChatMessage }

export const CHAT_HUB_URL = `${API_URL}/hubs/match-chat`

export async function getChat(matchId: number) {
  const { data } = await api.get<ApiEnvelope<ChatResponse>>(`/api/match/${matchId}/chat`)
  return data.data.messages
}

export async function sendChat(matchId: number, body: string, image?: File | null) {
  const form = new FormData()
  if (body.trim()) form.append('body', body.trim())
  if (image) form.append('image', image)
  const { data } = await api.post<ApiEnvelope<SendResponse>>(`/api/match/${matchId}/chat`, form)
  return data.data.sent
}
