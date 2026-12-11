import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import type { HubConnection } from '@microsoft/signalr'
import { CHAT_HUB_URL } from '../api/chat'
import { tokenStore } from './api'
import type { ChatMessage } from '../types'

// The hub only pushes messages; sending goes through the API so the screenshot upload and
// the captain/admin checks live in one place.
export async function connectMatchChat(
  matchId: number,
  onMessage: (message: ChatMessage) => void,
): Promise<HubConnection> {
  const connection = new HubConnectionBuilder()
    .withUrl(CHAT_HUB_URL, { accessTokenFactory: () => tokenStore.get() ?? '' })
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build()

  connection.on('MessageReceived', onMessage)
  await connection.start()
  await connection.invoke('JoinMatch', matchId)

  return connection
}
