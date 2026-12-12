$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
Write-Host "Patching $root"

$chat = Join-Path $root 'src/lib/matchChat.ts'
$veto = Join-Path $root 'src/pages/VetoPage.tsx'

if (-not (Test-Path $chat) -or -not (Test-Path $veto)) {
    throw 'Run this from the frontend root (the folder with src/pages/VetoPage.tsx).'
}

$chatBody = @'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import type { HubConnection } from '@microsoft/signalr'
import { CHAT_HUB_URL } from '../api/chat'
import { tokenStore } from './api'
import type { ChatMessage } from '../types'

export type MatchRoomStatus = 'connecting' | 'live' | 'reconnecting' | 'offline'

export type MatchRoomHandlers = {
  onMessage?: (message: ChatMessage) => void
  onVetoChanged?: () => void
  onStatus?: (status: MatchRoomStatus) => void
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
    } catch (e) {
      console.error('match room rejoin failed', e)
      handlers.onStatus?.('offline')
    }
  })
  connection.onclose(() => handlers.onStatus?.('offline'))

  handlers.onStatus?.('connecting')
  await connection.start()
  await join()
  handlers.onStatus?.('live')

  return connection
}
'@

Set-Content -Path $chat -Value $chatBody -Encoding utf8
Write-Host '  wrote src/lib/matchChat.ts'

$text = Get-Content -Path $veto -Raw -Encoding utf8

$before = $text.Length

$text = $text.Replace(
  "import { connectMatchRoom } from '../lib/matchChat'",
  "import { connectMatchRoom } from '../lib/matchChat'`r`nimport type { MatchRoomStatus } from '../lib/matchChat'")

$text = $text.Replace(
  "  const [error, setError] = useState('')",
  "  const [error, setError] = useState('')`r`n  const [live, setLive] = useState<MatchRoomStatus>('connecting')")

$text = $text.Replace(
  "connectMatchRoom(matchId, { onVetoChanged: () => void load(true) })",
  "connectMatchRoom(matchId, { onVetoChanged: () => void load(true), onStatus: setLive })")

$anchor = @'
        {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
      </h1>
'@

$indicator = @'
        {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
      </h1>

      {live !== 'live' && (
        <p className="mt-3 text-xs uppercase tracking-[0.2em] text-val-muted">
          {live === 'offline'
            ? 'Live updates are off, refresh to see the other captain.'
            : 'Connecting live updates...'}
        </p>
      )}
'@

if (-not $text.Contains($anchor)) {
    throw 'Could not find the match title block in VetoPage.tsx. Nothing was changed there.'
}

$text = $text.Replace($anchor, $indicator)

Set-Content -Path $veto -Value $text -Encoding utf8
Write-Host "  patched src/pages/VetoPage.tsx ($before -> $($text.Length) chars)"
Write-Host ''
Write-Host 'Done. Reload both captain tabs and try the veto again.'
