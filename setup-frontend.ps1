# Valorant 5v5 - frontend: live veto
# Put this file in the repo root or in client\ and run it. It targets the client folder
# automatically when it sees the solution next to it.
#
# Writes three files together (lib/matchChat.ts is renamed from connectMatchChat to
# connectMatchRoom, so all three have to land at once):
#     src/lib/matchChat.ts, src/pages/MatchPage.tsx, src/pages/VetoPage.tsx
#
# Run it together with the backend file (backend-veto-live.txt), then: npm run build

$ErrorActionPreference = 'Stop'

$base = (Get-Location).Path
if ((Test-Path (Join-Path $base 'ValorantTournament.slnx')) -and (Test-Path (Join-Path $base 'client'))) {
    $base = Join-Path $base 'client'
}

function Write-Utf8File([string]$relative, [string]$content) {
    $full = Join-Path $base $relative
    $dir = Split-Path $full -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    Set-Content -Path $full -Value $content -Encoding UTF8 -NoNewline
    Write-Host "  $relative"
}

Write-Host "Writing into $base"

Write-Utf8File 'src/lib/matchChat.ts' @'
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

'@

Write-Utf8File 'src/pages/MatchPage.tsx' @'
import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Field, Panel, SectionTitle } from '../components/ui'
import { getMatch, enterMapResult, revertResult, setMatchTime } from '../api/matches'
import { API_URL } from '../lib/api'
import { connectMatchRoom } from '../lib/matchChat'
import { getChat, sendChat } from '../api/chat'
import { getVeto, startVeto } from '../api/veto'
import { session } from '../lib/session'
import type { ChatMessage, Match, Veto } from '../types'

const statusTone = (status: Match['status']) =>
  status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'soon' : 'done'

// Cloudinary returns a full URL; a locally stored screenshot comes back as /uploads/...
const imageSrc = (url: string) => (/^https?:\/\//i.test(url) ? url : `${API_URL}${url}`)

const toLocalInput = (value: string | null) => {
  if (!value) return ''
  const d = new Date(value)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export default function MatchPage() {
  const { id } = useParams()
  const matchId = Number(id)

  const [match, setMatch] = useState<Match | null>(null)
  const [veto, setVeto] = useState<Veto | null>(null)
  const [loading, setLoading] = useState(true)

  const [mapScores, setMapScores] = useState<Record<number, { a: string; b: string }>>({})
  const [chat, setChat] = useState<ChatMessage[] | null>(null)
  const [chatBody, setChatBody] = useState('')
  const [chatFile, setChatFile] = useState<File | null>(null)
  const [chatBusy, setChatBusy] = useState(false)
  const chatEnd = useRef<HTMLDivElement | null>(null)
  const [time, setTime] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [note, setNote] = useState('')

  const setMapScore = (mapNumber: number, side: 'a' | 'b', value: string) =>
    setMapScores((prev) => ({
      ...prev,
      [mapNumber]: { a: prev[mapNumber]?.a ?? '', b: prev[mapNumber]?.b ?? '', [side]: value },
    }))

  const isAdmin = session.isAdmin()
  const signedIn = Boolean(session.get())

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const result = await getMatch(matchId)
      setMatch(result.match)
      setTime(toLocalInput(result.match?.scheduledAt ?? null))
      if (signedIn) {
        try {
          const vetoResult = await getVeto(matchId)
          setVeto(vetoResult.veto)
        } catch {
          setVeto(null)
        }
      }
    } catch {
      setMatch(null)
    } finally {
      setLoading(false)
    }
  }, [matchId, signedIn])

  useEffect(() => {
    void load()
  }, [load])

  const refresh = useCallback(async () => {
    try {
      const result = await getMatch(matchId)
      setMatch(result.match)
    } catch {
      // A live refresh is best effort; the page keeps what it already shows.
    }
  }, [matchId])

  const addMessage = useCallback((message: ChatMessage) => {
    setChat((prev) => {
      if (!prev) return prev
      if (prev.some((m) => m.id === message.id)) return prev
      return [...prev, message]
    })
  }, [])

  useEffect(() => {
    if (!match || !signedIn) {
      setChat(null)
      return
    }

    let connection: { stop: () => Promise<void> } | null = null
    let cancelled = false

    const open = async () => {
      try {
        const messages = await getChat(match.id)
        if (cancelled) return
        setChat(messages)

        try {
          const hub = await connectMatchRoom(match.id, {
            onMessage: addMessage,
            // The veto finishing creates the maps, so the page refetches when it moves.
            onVetoChanged: () => void refresh(),
          })
          if (cancelled) {
            await hub.stop()
            return
          }
          connection = hub
        } catch {
          // Live updates are a bonus; the messages still load and send without them.
        }
      } catch {
        if (!cancelled) setChat(null)
      }
    }

    void open()

    return () => {
      cancelled = true
      void connection?.stop()
    }
  }, [match, signedIn, addMessage, refresh])

  useEffect(() => {
    chatEnd.current?.scrollIntoView({ block: 'nearest' })
  }, [chat])

  const submitChat = async () => {
    if (!match || chatBusy) return
    if (!chatBody.trim() && !chatFile) return

    setChatBusy(true)
    setError('')
    try {
      const sent = await sendChat(match.id, chatBody, chatFile)
      addMessage(sent)
      setChatBody('')
      setChatFile(null)
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not send that.')
    } finally {
      setChatBusy(false)
    }
  }

  async function run(action: () => Promise<unknown>, done: string) {
    setBusy(true)
    setError('')
    setNote('')
    try {
      await action()
      setNote(done)
      await load()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Something went wrong.')
    } finally {
      setBusy(false)
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-4xl px-5 py-20">
        <EmptyState title="Loading" hint="Fetching the match." />
      </div>
    )
  }

  if (!match) {
    return (
      <div className="mx-auto max-w-4xl px-5 py-20">
        <h1 className="text-4xl">Match not found</h1>
        <Link to="/tournaments" className="mt-3 inline-block text-val-red hover:underline">
          Back to tournaments
        </Link>
      </div>
    )
  }

  const played = match.status === 'Done' || match.status === 'Forfeit'
  const ready = match.teamAName && match.teamBName && !played

  return (
    <div className="mx-auto max-w-4xl px-5 py-12">
      <Link
        to="/tournaments"
        className="text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
      >
        <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
        Tournaments
      </Link>

      <div className="mt-6 flex flex-wrap items-center gap-3">
        <Chip tone={statusTone(match.status)}>{match.status}</Chip>
        <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
          {match.roundName} - BO{match.bestOf}
        </span>
        {match.scheduledAt && (
          <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
            {new Date(match.scheduledAt).toLocaleString('en-GB', {
              day: '2-digit',
              month: 'short',
              hour: '2-digit',
              minute: '2-digit',
            })}
          </span>
        )}
      </div>

      <Panel className="mt-6 p-6">
        <div className="grid grid-cols-[1fr_auto_1fr] items-center gap-4">
          <div className="text-right">
            <p className="font-display text-2xl leading-tight">{match.teamAName ?? 'TBD'}</p>
            {match.winnerTeamId === match.teamAId && played && (
              <p className="mt-1 text-[10px] uppercase tracking-[0.2em] text-val-red">Winner</p>
            )}
          </div>
          <div className="font-display text-4xl tabular text-val-white/80">
            {played
              ? `${match.teamAScore} - ${match.teamBScore}`
              : match.teamAMapWins + match.teamBMapWins > 0
                ? `${match.teamAMapWins} - ${match.teamBMapWins}`
                : 'vs'}
          </div>
          <div>
            <p className="font-display text-2xl leading-tight">{match.teamBName ?? 'TBD'}</p>
            {match.winnerTeamId === match.teamBId && played && (
              <p className="mt-1 text-[10px] uppercase tracking-[0.2em] text-val-red">Winner</p>
            )}
          </div>
        </div>
      </Panel>

      {match.maps.length > 0 && (
        <div className="mt-8">
          <SectionTitle label="Maps" title="In play order" />
          <div className="mt-4 space-y-2">
            {match.maps.map((map) => (
              <Panel key={map.mapNumber} className="flex items-center justify-between px-4 py-3">
                <div className="flex items-center gap-3">
                  <span className="font-display text-lg text-val-muted tabular">M{map.mapNumber}</span>
                  <span className="text-sm">{map.mapName}</span>
                </div>
                <div className="flex items-center gap-4">
                  {map.teamAScore !== null && map.teamBScore !== null && (
                    <span className="font-display text-lg tabular text-val-white/85">
                      {map.teamAScore} - {map.teamBScore}
                    </span>
                  )}
                  <span className="text-[10px] uppercase tracking-[0.16em] text-val-muted">
                    {map.sidePickedByTeamId === match.teamAId
                      ? `${match.teamAName} picks side`
                      : map.sidePickedByTeamId === match.teamBId
                        ? `${match.teamBName} picks side`
                        : 'Side to be picked'}
                  </span>
                </div>
              </Panel>
            ))}
          </div>
        </div>
      )}

      {signedIn && ready && (
        <div className="mt-8 flex flex-wrap items-center gap-3">
          {veto ? (
            <Button to={`/matches/${match.id}/veto`} variant="ghost">
              {veto.state === 'Completed' ? 'Veto result' : 'Open veto'}
            </Button>
          ) : (
            <Button
              variant="ghost"
              disabled={busy}
              onClick={() => run(() => startVeto(match.id), 'Veto started.')}
            >
              Start veto
            </Button>
          )}
          <span className="text-xs text-val-muted">
            {veto && veto.state === 'InProgress'
              ? `Step ${veto.currentStepNumber} of ${veto.totalSteps}`
              : 'Only the two captains and the admin can run the veto.'}
          </span>
        </div>
      )}

      {note && <p className="mt-4 text-sm text-val-red">{note}</p>}
      {error && <p className="mt-4 text-sm text-val-red">{error}</p>}

      {chat !== null && (
        <div className="mt-10 border-t border-line-soft pt-8">
          <SectionTitle label="Match room" title="Chat and screenshots" />

          <Panel className="mt-4 p-4">
            {chat.length === 0 ? (
              <p className="text-xs text-val-muted">
                Nothing here yet. The captain posts the result screenshot and the admin enters the score.
              </p>
            ) : (
              <div className="max-h-[28rem] space-y-3 overflow-y-auto pr-1">
                {chat.map((message) => (
                  <div key={message.id} className="border border-line-soft px-3 py-2">
                    <div className="flex items-baseline justify-between gap-3">
                      <span className="font-display text-xs uppercase tracking-[0.16em] text-val-white/80">
                        {message.senderName}
                      </span>
                      <span className="text-[10px] text-val-muted">
                        {new Date(message.sentAt).toLocaleString()}
                      </span>
                    </div>
                    {message.body && <p className="mt-1 whitespace-pre-wrap text-sm">{message.body}</p>}
                    {message.imageUrl && (
                      <a href={imageSrc(message.imageUrl)} target="_blank" rel="noreferrer">
                        <img
                          src={imageSrc(message.imageUrl)}
                          alt="Result screenshot"
                          className="mt-2 max-h-64 border border-line-soft"
                        />
                      </a>
                    )}
                  </div>
                ))}
                <div ref={chatEnd} />
              </div>
            )}

            <div className="mt-4 flex flex-wrap items-center gap-2">
              <input
                value={chatBody}
                onChange={(e) => setChatBody(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && !e.shiftKey) {
                    e.preventDefault()
                    void submitChat()
                  }
                }}
                placeholder="Party code, map result..."
                className="min-w-0 flex-1 border border-line bg-ink px-3 py-2 text-sm outline-none placeholder:text-val-muted/60 focus:border-val-red"
              />
              <label className="cursor-pointer border border-line px-3 py-2 text-[10px] uppercase tracking-[0.16em] text-val-muted hover:text-val-white">
                {chatFile ? chatFile.name.slice(0, 18) : 'Screenshot'}
                <input
                  type="file"
                  accept="image/png,image/jpeg,image/webp"
                  className="hidden"
                  onChange={(e) => setChatFile(e.target.files?.[0] ?? null)}
                />
              </label>
              <Button size="sm" disabled={chatBusy || (!chatBody.trim() && !chatFile)} onClick={() => void submitChat()}>
                Send
              </Button>
            </div>
          </Panel>
        </div>
      )}

      {isAdmin && (
        <div className="mt-10 border-t border-line-soft pt-8">
          <SectionTitle label="Admin" title="Result and schedule" />

          <div className="mt-5 grid gap-6 md:grid-cols-2">
            <Panel className="p-5">
              <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Match time</p>
              <div className="mt-3 space-y-3">
                <Field
                  label="Scheduled at"
                  type="datetime-local"
                  value={time}
                  onChange={(e) => setTime(e.target.value)}
                />
                <div className="flex gap-2">
                  <Button
                    size="sm"
                    disabled={busy}
                    onClick={() =>
                      run(
                        () => setMatchTime(match.id, time ? new Date(time).toISOString() : null),
                        'Time saved.',
                      )
                    }
                  >
                    Save time
                  </Button>
                  <Button
                    size="sm"
                    variant="quiet"
                    disabled={busy}
                    onClick={() => run(() => setMatchTime(match.id, null), 'Time cleared.')}
                  >
                    Clear
                  </Button>
                </div>
              </div>
            </Panel>

            <Panel className="p-5">
              <div className="flex items-center justify-between">
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                  Maps {played ? '(confirmed)' : ''}
                </p>
                <span className="font-display text-sm tabular text-val-white/70">
                  {match.teamAMapWins} - {match.teamBMapWins}
                </span>
              </div>

              {match.resultLocked && (
                <p className="mt-2 text-xs text-val-muted">
                  A later match has been played, so this result is locked. Revert that one first.
                </p>
              )}

              <p className="mt-2 text-[11px] text-val-muted">
                Left box is {match.teamAName ?? 'team A'}, right is {match.teamBName ?? 'team B'}.
              </p>

              {match.maps.length === 0 && (
                <p className="mt-3 text-xs text-val-muted">
                  Finish the veto first. Each map then shows up here for its score.
                </p>
              )}

              <div className="mt-3 space-y-2">
                {match.maps.map((map) => {
                  const entered = map.teamAScore !== null && map.teamBScore !== null
                  const draft = mapScores[map.mapNumber] ?? { a: '', b: '' }
                  return (
                    <div key={map.mapNumber} className="border border-line-soft px-3 py-2.5">
                      <div className="flex items-center justify-between gap-3">
                        <p className="min-w-0 truncate text-sm">
                          <span className="font-display tabular text-val-muted">M{map.mapNumber}</span>{' '}
                          {map.mapName}
                        </p>
                        {entered && (
                          <span className="font-display text-sm tabular text-val-white/85">
                            {map.teamAScore} - {map.teamBScore}
                          </span>
                        )}
                      </div>

                      {!entered && (
                        <div className="mt-2 flex items-center gap-2">
                          <input
                            type="number"
                            min={0}
                            value={draft.a}
                            onChange={(e) => setMapScore(map.mapNumber, 'a', e.target.value)}
                            className="w-20 border border-line bg-ink px-2 py-2 text-center text-sm tabular outline-none focus:border-val-red"
                          />
                          <span className="font-display text-val-muted">-</span>
                          <input
                            type="number"
                            min={0}
                            value={draft.b}
                            onChange={(e) => setMapScore(map.mapNumber, 'b', e.target.value)}
                            className="w-20 border border-line bg-ink px-2 py-2 text-center text-sm tabular outline-none focus:border-val-red"
                          />
                          <Button
                            size="sm"
                            disabled={busy || draft.a === '' || draft.b === '' || match.resultLocked}
                            onClick={() =>
                              run(
                                () => enterMapResult(match.id, map.mapNumber, Number(draft.a), Number(draft.b)),
                                `Map ${map.mapNumber} saved.`,
                              )
                            }
                          >
                            Approve
                          </Button>
                        </div>
                      )}
                    </div>
                  )
                })}
              </div>

              {played && (
                <div className="mt-4">
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy || match.resultLocked}
                    onClick={() => run(() => revertResult(match.id), 'Result reverted.')}
                  >
                    Revert
                  </Button>
                </div>
              )}
            </Panel>
          </div>
        </div>
      )}
    </div>
  )
}

'@

Write-Utf8File 'src/pages/VetoPage.tsx' @'
import { useCallback, useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Panel, SectionTitle } from '../components/ui'
import { getMatch } from '../api/matches'
import { listTeams } from '../api/teams'
import { actVeto, getVeto, startVeto } from '../api/veto'
import { connectMatchRoom } from '../lib/matchChat'
import { session } from '../lib/session'
import type { Match, Team, Veto } from '../types'

export default function VetoPage() {
  const { id } = useParams()
  const matchId = Number(id)
  // Read the session once: session.get() returns a fresh object each call, which would
  // make the loader a new function on every render and loop forever.
  const [user] = useState(() => session.get())
  const isAdmin = session.isAdmin()

  const [match, setMatch] = useState<Match | null>(null)
  const [veto, setVeto] = useState<Veto | null>(null)
  const [myTeamId, setMyTeamId] = useState<number | null>(null)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const load = useCallback(async (silent = false) => {
    if (!silent) setLoading(true)
    try {
      const result = await getMatch(matchId)
      setMatch(result.match)

      if (result.match && user) {
        const teams = await listTeams(result.match.tournamentId)
        const mine = teams.find((t: Team) => t.captainUserId === user.id)
        setMyTeamId(mine?.id ?? null)
      }

      try {
        const vetoResult = await getVeto(matchId)
        setVeto(vetoResult.veto)
      } catch {
        setVeto(null)
      }
    } catch {
      setMatch(null)
    } finally {
      if (!silent) setLoading(false)
    }
  }, [matchId, user?.id])

  useEffect(() => {
    void load()
  }, [load])

  // Live veto: the other captain's pick lands here without a refresh.
  useEffect(() => {
    if (!user) return

    let connection: { stop: () => Promise<void> } | null = null
    let cancelled = false

    const open = async () => {
      try {
        const hub = await connectMatchRoom(matchId, { onVetoChanged: () => void load(true) })
        if (cancelled) {
          await hub.stop()
          return
        }
        connection = hub
      } catch {
        // Live updates are a bonus; the page still works with a manual refresh.
      }
    }

    void open()

    return () => {
      cancelled = true
      void connection?.stop()
    }
  }, [matchId, user?.id, load])

  async function start() {
    setBusy(true)
    setError('')
    try {
      await startVeto(matchId)
      await load()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not start the veto.')
    } finally {
      setBusy(false)
    }
  }

  async function act(mapId: number) {
    if (!veto) return
    setBusy(true)
    setError('')
    try {
      await actVeto(matchId, veto.currentStepNumber, mapId)
      await load()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'That action was refused.')
    } finally {
      setBusy(false)
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-20">
        <EmptyState title="Loading" hint="Fetching the veto." />
      </div>
    )
  }

  if (!match) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-20">
        <h1 className="text-4xl">Match not found</h1>
      </div>
    )
  }

  const running = veto?.state === 'InProgress'
  const myTurn = Boolean(running && myTeamId && veto?.currentStepTeamId === myTeamId)
  const canAct = Boolean(running && (myTurn || isAdmin))

  return (
    <div className="mx-auto max-w-5xl px-5 py-12">
      <Link
        to={`/matches/${match.id}`}
        className="text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
      >
        <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
        Back to the match
      </Link>

      <div className="mt-6 flex flex-wrap items-center gap-3">
        <Chip tone="live">Veto</Chip>
        <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
          {match.roundName} - BO{match.bestOf}
        </span>
      </div>

      <h1 className="mt-4 text-4xl md:text-5xl">
        {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
      </h1>

      {!veto && (
        <Panel className="mt-8 p-6">
          <p className="text-sm text-val-muted">
            The veto needs exactly seven active maps. Both captains can start it, or the admin can.
          </p>
          <div className="mt-4">
            <Button disabled={busy} onClick={start}>
              Start veto
            </Button>
          </div>
          {error && <p className="mt-3 text-sm text-val-red">{error}</p>}
        </Panel>
      )}

      {veto && running && (
        <Panel className="mt-8 p-6">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <div>
              <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                Step {veto.currentStepNumber} of {veto.totalSteps}
              </p>
              <p className="mt-2 font-display text-2xl">
                {veto.steps[veto.currentStepNumber - 1]?.teamName}{' '}
                <span className="text-val-red">
                  {veto.currentStepAction === 'Ban' ? 'bans a map' : 'picks a map'}
                </span>
              </p>
            </div>
            <Chip tone={myTurn ? 'live' : 'done'}>
              {myTurn ? 'Your turn' : isAdmin ? 'Admin override' : 'Waiting'}
            </Chip>
          </div>
        </Panel>
      )}

      {veto && (running || veto.state === 'Completed') && (
        <div className="mt-8">
          <SectionTitle
            label={running ? 'Map pool' : 'Final maps'}
            title={running ? 'Click a map to act' : 'In play order'}
          />

          {running ? (
            <div className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
              {veto.availableMaps.map((map) => (
                <button
                  key={map.id}
                  disabled={!canAct || busy}
                  onClick={() => act(map.id)}
                  className={[
                    'cut-tl-br group relative h-24 overflow-hidden border border-line bg-surface/60 text-left transition-all duration-200',
                    canAct
                      ? 'hover:-translate-y-0.5 hover:border-val-red'
                      : 'cursor-not-allowed opacity-60',
                  ].join(' ')}
                >
                  {map.imageUrl && (
                    <img
                      src={map.imageUrl}
                      alt=""
                      className="absolute inset-0 h-full w-full object-cover opacity-40 transition-opacity duration-200 group-hover:opacity-55"
                    />
                  )}
                  <div className="absolute inset-0 bg-gradient-to-t from-ink via-ink/60 to-transparent" />
                  <div className="relative flex h-full flex-col justify-end p-4">
                    <div className="flex items-end justify-between gap-2">
                      <span className="font-display text-lg leading-none">{map.name}</span>
                      <span className="text-[9px] uppercase tracking-[0.2em] text-val-muted">
                        {veto.currentStepAction === 'Ban' ? 'Ban' : 'Pick'}
                      </span>
                    </div>
                  </div>
                </button>
              ))}
            </div>
          ) : (
            <div className="mt-4 space-y-2">
              {veto.maps.map((map) => (
                <Panel key={map.mapNumber} className="flex items-center justify-between px-4 py-3">
                  <div className="flex items-center gap-3">
                    <span className="font-display text-lg text-val-muted tabular">M{map.mapNumber}</span>
                    <span className="text-sm">{map.mapName}</span>
                  </div>
                  <span className="text-[10px] uppercase tracking-[0.16em] text-val-muted">
                    {map.sidePickedByTeamId === match.teamAId
                      ? `${match.teamAName} picks side`
                      : map.sidePickedByTeamId === match.teamBId
                        ? `${match.teamBName} picks side`
                        : 'Side to be picked'}
                  </span>
                </Panel>
              ))}
            </div>
          )}

          {error && <p className="mt-4 text-sm text-val-red">{error}</p>}
        </div>
      )}

      {veto && (
        <div className="mt-10">
          <SectionTitle label="History" title="Every step" />
          <div className="mt-4 space-y-1.5">
            {veto.steps.map((step) => (
              <div
                key={step.stepNumber}
                className={[
                  'flex items-center justify-between border-l-2 px-4 py-2 text-sm',
                  step.actedAt ? 'border-line text-val-white/80' : 'border-val-red/50 text-val-muted',
                ].join(' ')}
              >
                <div className="flex items-center gap-3">
                  <span className="font-display text-xs text-val-muted tabular">
                    {String(step.stepNumber).padStart(2, '0')}
                  </span>
                  <span>{step.teamName}</span>
                  <span
                    className={step.action === 'Ban' ? 'text-val-red/80' : 'text-val-white/60'}
                  >
                    {step.action}
                  </span>
                  {step.actedByAdmin && (
                    <span className="text-[9px] uppercase tracking-[0.2em] text-val-muted">admin</span>
                  )}
                </div>
                <span className={step.mapName ? 'text-val-white' : 'text-val-muted/60'}>
                  {step.mapName ?? 'waiting'}
                </span>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  )
}

'@

Write-Host 'Done. Run: npm run build'
