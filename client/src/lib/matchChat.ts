import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import type { HubConnection } from '@microsoft/signalr'
import { CHAT_HUB_URL } from '../api/chat'
import { onIdentityChange, tokenStore } from './session'
import { refreshAccessToken } from './api'
import type { ChatMessage } from '../types'

export type MatchRoomStatus = 'connecting' | 'live' | 'reconnecting' | 'offline'

export type MatchRoomHandlers = {
  onMessage?: (message: ChatMessage) => void
  onVetoChanged?: () => void
  onStatus?: (status: MatchRoomStatus) => void
  // Fired after every successful (re)join so the page can refetch what it
  // missed while the socket was down; pushes alone lose that window.
  onRejoined?: () => void
}

// One connection per open match room. The hub only pushes: every change still goes through
// the API, so the captain/admin checks stay in one place.
export async function connectMatchRoom(
  matchId: number,
  handlers: MatchRoomHandlers,
): Promise<HubConnection> {
  const connection = new HubConnectionBuilder()
    .withUrl(CHAT_HUB_URL, {
      // Refresh before every (re)connect: a page open past the access token's
      // ten minutes would otherwise reconnect with an expired token, fail all
      // four automatic retries, and stay offline until a reload.
      accessTokenFactory: async () =>
        (await refreshAccessToken()) ?? tokenStore.get() ?? '',
    })
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build()

  const join = async () => {
    const joined = await connection.invoke<boolean>('JoinMatch', matchId)
    if (!joined) throw new Error(`The server refused the room for match ${matchId}.`)
  }

  if (handlers.onMessage) connection.on('MessageReceived', handlers.onMessage)
  if (handlers.onVetoChanged) connection.on('VetoChanged', () => handlers.onVetoChanged?.())

  // A reconnect is a brand new connection on the server, so the group has to be joined again.
  // Without this the room goes quiet for good after any network blip or API restart.
  connection.onreconnecting(() => handlers.onStatus?.('reconnecting'))
  connection.onreconnected(async () => {
    try {
      await join()
      handlers.onStatus?.('live')
      handlers.onRejoined?.()
    } catch (e) {
      // Refused on rejoin means the room is no longer ours (admin removed,
      // team taken out, session killed). Stop instead of holding an open
      // socket that receives nothing and retries nothing.
      console.error('match room rejoin failed', e)
      handlers.onStatus?.('offline')
      await connection.stop().catch(() => undefined)
    }
  })
  connection.onclose(() => handlers.onStatus?.('offline'))

  handlers.onStatus?.('connecting')
  try {
    await connection.start()
    await join()
    handlers.onRejoined?.()
  } catch (e) {
    // A refused join used to leak the open socket and leave the page stuck on
    // "connecting" forever: nothing stopped the connection and no status ever
    // reported the failure.
    handlers.onStatus?.('offline')
    await connection.stop().catch(() => undefined)
    throw e
  }
  handlers.onStatus?.('live')

  // The connection carries the identity it joined with. If the account
  // changes in another tab, stop receiving as the old one; the page effect
  // keyed by user id opens a fresh connection for the new account.
  const offIdentity = onIdentityChange(() => {
    handlers.onStatus?.('offline')
    void connection.stop().catch(() => undefined)
  })
  connection.onclose(() => offIdentity())

  return connection
}
