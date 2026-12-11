import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import type { HubConnection } from '@microsoft/signalr'
import { CHAT_HUB_URL } from '../api/chat'
import { tokenStore } from './api'
import type { ChatMessage } from '../types'

export type MatchRoomHandlers = {
  onMessage?: (message: ChatMessage) => void
  onVetoChanged?: () => void
}

// One connection per open match room. The hub only pushes: every change still goes through
// the API, so the captain/admin checks stay in one place.
export async function connectMatchRoom(
  matchId: number,
  handlers: MatchRoomHandlers,
): Promise<HubConnection> {
  const connection = new HubConnectionBuilder()
    .withUrl(CHAT_HUB_URL, { accessTokenFactory: () => tokenStore.get() ?? '' })
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build()

  if (handlers.onMessage) connection.on('MessageReceived', handlers.onMessage)
  if (handlers.onVetoChanged) connection.on('VetoChanged', () => handlers.onVetoChanged?.())

  await connection.start()
  await connection.invoke('JoinMatch', matchId)

  return connection
}
