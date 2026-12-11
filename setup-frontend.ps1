# Valorant 5v5 - frontend: the match room (chat + screenshots)
# Put this file in the repo root or in client\ and run it. It targets the client folder
# automatically when it sees the solution next to it.
#
# Run this first, once, in the client folder:
#     npm install @microsoft/signalr
#
# Then run this file and: npm run build
# Run it together with the backend file (backend-chat.txt).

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

Write-Utf8File 'src/types.ts' @'
export type MapDTO = {
  id: number
  name: string
  imageUrl: string
  isActive: boolean
}

export type MapListResponse = {
  isSuccess: boolean
  message: string | null
  maps: MapDTO[]
}

export type MapResponse = {
  isSuccess: boolean
  message: string | null
  map: MapDTO | null
}

export type LoginResponse = {
  id: string
  userName: string
  message: string
  isAuthenticated: boolean
  isVerified: boolean
  email: string
  role: string
  token: string
  expiresOn: string
}

export type AuthUser = {
  id: string
  userName: string
  email: string
  role: string
  token: string
  expiresOn: string
}

export type RegisterRequest = {
  userName: string
  discordId: string
  riotId: string
  email: string
  password: string
}

export type RegisterResult = {
  message: string
  email: string
  role: string
}

export type AddAdminRequest = RegisterRequest

export type OtpResult = {
  message: string
  isVerified?: boolean
  isSuccess?: boolean
}

export type ResetResult = {
  message: string
  isAuthenticated: boolean
}

export type TournamentStatus = 'Draft' | 'Registration' | 'Running' | 'Finished'

export type Tournament = {
  id: number
  name: string
  slug: string
  hasLowerBracket: boolean
  registrationOpenAt: string
  registrationCloseAt: string
  status: TournamentStatus
  bracketGeneratedAt: string | null
  teamCount: number
  registrationOpen: boolean
  createdAt: string
}

export type TournamentList = {
  isSuccess: boolean
  message: string | null
  tournaments: Tournament[]
}

export type TournamentResult = {
  isSuccess: boolean
  message: string | null
  tournament: Tournament | null
}

export type TeamMember = {
  userId: string
  userName: string
  riotId: string
  discordId: string
  role: 'Captain' | 'Player'
  joinedAt: string
}

export type TeamStatus = 'Incomplete' | 'Registered' | 'WithdrawalRequested' | 'Withdrawn'

export type Team = {
  id: number
  tournamentId: number
  tournamentName: string
  name: string
  captainUserId: string
  status: TeamStatus
  memberCount: number
  minMembers: number
  maxMembers: number
  pendingInvites: number
  inviteSlotsLeft: number
  createdAt: string
  members: TeamMember[]
}

export type TeamList = {
  isSuccess: boolean
  message: string | null
  teams: Team[]
}

export type TeamResult = {
  isSuccess: boolean
  message: string | null
  team: Team | null
}

export type Invite = {
  id: number
  teamId: number
  teamName: string
  tournamentId: number
  tournamentName: string
  invitedRiotId: string | null
  invitedEmail: string | null
  invitedUserName: string
  status: 'Pending' | 'Accepted' | 'Declined' | 'Expired' | 'Cancelled'
  createdAt: string
  expiresAt: string
  respondedAt: string | null
}

export type InviteList = {
  isSuccess: boolean
  message: string | null
  invites: Invite[]
}

export type InviteResult = {
  isSuccess: boolean
  message: string | null
  invite: Invite | null
}

export type MatchStatus = 'Scheduled' | 'AwaitingResult' | 'Done' | 'Bye' | 'Forfeit'

export type MatchMap = {
  mapNumber: number
  mapId: number
  mapName: string
  sidePickedByTeamId: number | null
  winnerTeamId: number | null
  teamAScore: number | null
  teamBScore: number | null
  resultEnteredAt: string | null
}

export type Match = {
  id: number
  tournamentId: number
  tournamentName: string
  roundId: number
  roundName: string
  roundNumber: number
  isLowerBracket: boolean
  positionInRound: number
  bestOf: number
  teamAId: number | null
  teamAName: string | null
  teamBId: number | null
  teamBName: string | null
  scheduledAt: string | null
  status: MatchStatus
  winnerTeamId: number | null
  winnerName: string | null
  teamAScore: number
  teamBScore: number
  teamAMapWins: number
  teamBMapWins: number
  nextMatchId: number | null
  loserNextMatchId: number | null
  confirmedAt: string | null
  resultLocked: boolean
  maps: MatchMap[]
}

export type BracketRound = {
  id: number
  roundNumber: number
  name: string
  isLowerBracket: boolean
  bestOf: number
  scheduledAt: string | null
  matches: Match[]
}

export type Bracket = {
  tournamentId: number
  tournamentName: string
  hasLowerBracket: boolean
  bracketGeneratedAt: string | null
  teamCount: number
  upperBracket: BracketRound[]
  lowerBracket: BracketRound[]
  grandFinal: Match | null
}

export type BracketResponse = {
  isSuccess: boolean
  message: string | null
  bracket: Bracket | null
}

export type MatchListResponse = {
  isSuccess: boolean
  message: string | null
  matches: Match[]
}

export type MatchResponse = {
  isSuccess: boolean
  message: string | null
  match: Match | null
}

export type StandingRow = {
  teamId: number
  teamName: string
  played: number
  wins: number
  losses: number
  mapWins: number
  mapLosses: number
  mapDiff: number
  status: string
}

export type StandingsResponse = {
  isSuccess: boolean
  message: string | null
  standings: StandingRow[]
}

export type MatchResultLog = {
  id: number
  teamAScore: number
  teamBScore: number
  winnerTeamId: number | null
  screenshotUrl: string | null
  enteredByAdminId: string
  createdAt: string
}

export type MatchResultLogListResponse = {
  isSuccess: boolean
  message: string | null
  logs: MatchResultLog[]
}

export type VetoMap = {
  id: number
  name: string
  imageUrl: string
}

export type VetoStep = {
  stepNumber: number
  teamId: number
  teamName: string
  action: 'Ban' | 'Pick'
  mapId: number | null
  mapName: string | null
  actedAt: string | null
  actedByAdmin: boolean
}

export type VetoMapResult = {
  mapNumber: number
  mapId: number
  mapName: string
  sidePickedByTeamId: number | null
}

export type Veto = {
  id: number
  matchId: number
  bestOf: number
  state: 'Pending' | 'InProgress' | 'Completed' | 'Cancelled'
  firstPickTeamId: number
  firstPickTeamName: string
  otherTeamId: number
  otherTeamName: string
  currentStepNumber: number
  totalSteps: number
  currentStepTeamId: number | null
  currentStepAction: 'Ban' | 'Pick' | null
  startedAt: string
  completedAt: string | null
  steps: VetoStep[]
  availableMaps: VetoMap[]
  maps: VetoMapResult[]
}

export type VetoResponse = {
  isSuccess: boolean
  message: string | null
  veto: Veto | null
}

export type ChatMessage = {
  id: number
  senderUserId: string
  senderName: string
  type: 'Text' | 'Image' | 'System'
  body: string | null
  imageUrl: string | null
  sentAt: string
}

'@

Write-Utf8File 'src/api/chat.ts' @'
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

'@

Write-Utf8File 'src/lib/matchChat.ts' @'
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

'@

Write-Utf8File 'src/pages/MatchPage.tsx' @'
import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Field, Panel, SectionTitle } from '../components/ui'
import { getMatch, enterMapResult, revertResult, setMatchTime } from '../api/matches'
import { API_URL } from '../lib/api'
import { connectMatchChat } from '../lib/matchChat'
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
          const hub = await connectMatchChat(match.id, addMessage)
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
  }, [match, signedIn, addMessage])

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

Write-Host 'Done. Run: npm run build'
