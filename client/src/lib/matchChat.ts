import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import type { HubConnection, IRetryPolicy } from '@microsoft/signalr'
import { CHAT_HUB_URL } from '../api/chat'
import { onIdentityChange, session, tokenStore } from './session'
import { refreshAccessToken } from './api'
import type { ChatMessage } from '../types'

export type MatchRoomStatus = 'connecting' | 'live' | 'reconnecting' | 'offline'

export type MatchRoomHandlers = {
  onMessage?: (message: ChatMessage) => void
  onVetoChanged?: () => void
  onMatchChanged?: () => void
  onStatus?: (status: MatchRoomStatus) => void
  // Fired after a reconnect rejoin (not the first connect — the page
  // already loaded everything before opening the socket, and firing it
  // there doubled every fetch) so the page can refetch what it missed
  // while the socket was down; pushes alone lose that window.
  onRejoined?: () => void
}

// One connection per open match room. The hub only pushes: every change still goes through
// the API, so the captain/admin checks stay in one place.
// SignalR asks the factory twice per connect (negotiate, then the socket
// upgrade), so refreshing unconditionally rotated the refresh cookie twice
// per page open — four parallel rotations with match + veto tabs open,
// which is exactly the pattern token-theft detection watches for. Reuse the
// in-memory token while it still has a minute of life; refresh only when it
// is missing or about to expire.
function tokenClaims(token: string | null): { exp?: number; sst?: string } | null {
  if (!token) return null
  try {
    return JSON.parse(
      atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/')),
    ) as { exp?: number; sst?: string }
  } catch {
    return null
  }
}

function tokenStillFresh(token: string | null): token is string {
  const payload = tokenClaims(token)
  return typeof payload?.exp === 'number' && payload.exp * 1000 - Date.now() > 60_000
}

// tokenStillFresh trusts the device clock. A clock running minutes behind
// UTC still calls the token fresh after the server has dropped the socket
// for expiry, so every automatic reconnect offered the same dead token
// and the room stayed offline for good. A reconnect therefore forces one
// refresh of the token that was current when the connection dropped,
// whatever the clock says. Module-level so match + veto connections (and
// the negotiate/upgrade pair of factory calls) share one refresh, with a
// 15s dedupe so a failed refresh is retried on a later reconnect attempt
// instead of on every factory call.
let reconnectStaleToken: string | null | undefined
// The stale token belongs to the account that dropped. On an identity
// change it must not ride into the next account's first reconnect (and
// with no room open there is no per-connection handler to clear it).
onIdentityChange(() => {
  reconnectStaleToken = undefined
})
let forcedRefresh: Promise<string | null> | null = null
let lastForcedRefreshAt = 0

function refreshForReconnect(): Promise<string | null> {
  if (forcedRefresh) return forcedRefresh
  if (Date.now() - lastForcedRefreshAt < 15_000)
    return Promise.resolve(tokenStore.get())
  lastForcedRefreshAt = Date.now()
  forcedRefresh = refreshAccessToken().finally(() => {
    forcedRefresh = null
  })
  return forcedRefresh
}

// The default policy retries at 0/2/10/30s in lockstep: when the JWT
// expiry or a server restart drops every socket at once, they all come
// back in the same second. Jittered exponential backoff spreads the
// herd; after the last attempt the connection closes and the page's
// Reconnect button is the way back, as before. The first retry gets
// the widest relative spread (1-5s): that is the one a mass drop
// synchronizes, and the phase offset it creates carries through the
// later steps, which keep their previous ranges.
const jitteredReconnect: IRetryPolicy = {
  nextRetryDelayInMilliseconds: ({ previousRetryCount }) => {
    const ranges: [number, number][] = [
      [1_000, 5_000],
      [1_500, 4_500],
      [3_000, 9_000],
      [6_000, 18_000],
      [12_000, 36_000],
      [15_000, 45_000],
    ]
    if (previousRetryCount >= ranges.length) return null
    const [min, max] = ranges[previousRetryCount]
    return min + Math.random() * (max - min)
  },
}

export async function connectMatchRoom(
  matchId: number,
  handlers: MatchRoomHandlers,
  // Private admin chats to join alongside the shared room. The server
  // re-checks each one; a refused private join (captaincy changed since
  // the page loaded) is skipped, never fatal to the shared room.
  privateTeamIds: number[] = [],
): Promise<HubConnection> {
  const connection = new HubConnectionBuilder()
    .withUrl(CHAT_HUB_URL, {
      // A page open past the access token's ten minutes would otherwise
      // reconnect with an expired token and stay offline until a reload,
      // so refresh when the token is stale — but not on every ask.
      accessTokenFactory: async () => {
        const current = tokenStore.get()
        if (reconnectStaleToken !== undefined && current === reconnectStaleToken) {
          const fresh = await refreshForReconnect()
          if (fresh && fresh !== current) reconnectStaleToken = undefined
          return fresh ?? current ?? ''
        }
        if (tokenStillFresh(current)) return current
        return (await refreshAccessToken()) ?? current ?? ''
      },
    })
    .withAutomaticReconnect(jitteredReconnect)
    .configureLogging(LogLevel.Warning)
    .build()

  const join = async () => {
    const joined = await connection.invoke<boolean>('JoinMatch', matchId)
    if (!joined) throw new Error(`The server refused the room for match ${matchId}.`)
    for (const teamId of privateTeamIds) {
      await connection.invoke<boolean>('JoinPrivateChat', matchId, teamId).catch(() => false)
    }
  }

  if (handlers.onMessage) connection.on('MessageReceived', handlers.onMessage)
  if (handlers.onVetoChanged) connection.on('VetoChanged', () => handlers.onVetoChanged?.())
  if (handlers.onMatchChanged) connection.on('MatchChanged', () => handlers.onMatchChanged?.())

  // A reconnect is a brand new connection on the server, so the group has to be joined again.
  // Without this the room goes quiet for good after any network blip or API restart.
  connection.onreconnecting(() => {
    reconnectStaleToken = tokenStore.get()
    handlers.onStatus?.('reconnecting')
  })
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
    try {
      await connection.start()
      await join()
    } catch (firstError) {
      // A token minted before a password or email change is still fresh
      // by expiry, so the factory above keeps offering it and the server
      // refuses it for its stale security stamp. If this session is the
      // one that survived the change, its refresh cookie mints a token
      // with the new stamp: force one refresh and retry once. A session
      // that was signed out gets no token back and stays offline, which
      // is the point of the refusal.
      if (!session.get()) throw firstError
      const staleStamp = tokenClaims(tokenStore.get())?.sst
      const fresh = await refreshAccessToken()
      // Only a changed stamp can turn this refusal around; a plain
      // permission refusal would just rotate the cookie per click.
      if (!fresh || tokenClaims(fresh)?.sst === staleStamp) throw firstError
      // A refused join leaves the socket connected; a refused negotiate
      // leaves it disconnected. Stop first so start works either way.
      await connection.stop().catch(() => undefined)
      await connection.start()
      await join()
    }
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
