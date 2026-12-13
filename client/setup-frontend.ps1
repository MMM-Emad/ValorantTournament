$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path

if (-not (Test-Path (Join-Path $root 'src/pages/MatchPage.tsx'))) {
    throw 'Run this from the frontend root (the folder with src/pages/MatchPage.tsx).'
}

# Keep the originals next to the new ones before touching anything.
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $root ".backup-$stamp"
foreach ($relative in @('src/types.ts', 'src/components/BracketView.tsx', 'src/pages/MatchPage.tsx', 'src/pages/VetoPage.tsx', 'src/pages/TournamentDetailPage.tsx')) {
    $target = Join-Path $root $relative
    $destination = Join-Path $backup $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item $target $destination
}
Write-Host "Originals saved in .backup-$stamp"
Write-Host ''

$content = @'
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
  isLocked: boolean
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
[System.IO.File]::WriteAllText((Join-Path $root 'src/types.ts'), $content)
Write-Host '  wrote src/types.ts'

$content = @'
import { useEffect } from 'react'
import { Panel } from './ui'

// Shown instead of the match room until the round time arrives. Reloads itself the moment
// the match opens, so nobody has to sit on refresh.
export default function MatchLock({ scheduledAt }: { scheduledAt: string | null }) {
  useEffect(() => {
    if (!scheduledAt) return

    const opensIn = new Date(scheduledAt).getTime() - Date.now()
    if (opensIn <= 0) return

    const timer = window.setTimeout(() => window.location.reload(), opensIn + 1000)
    return () => window.clearTimeout(timer)
  }, [scheduledAt])

  return (
    <Panel className="mt-8 p-8 text-center">
      <p className="text-[10px] uppercase tracking-[0.3em] text-val-muted">Closed</p>
      <h2 className="mt-3 font-display text-3xl uppercase">This match has not opened yet</h2>
      <p className="mx-auto mt-4 max-w-md text-sm text-val-muted">
        {scheduledAt
          ? `It opens on ${new Date(scheduledAt).toLocaleString('en-GB', {
              day: '2-digit',
              month: 'short',
              hour: '2-digit',
              minute: '2-digit',
            })}.`
          : 'The admin has not set a time for this round yet.'}
      </p>
    </Panel>
  )
}

'@
[System.IO.File]::WriteAllText((Join-Path $root 'src/components/MatchLock.tsx'), $content)
Write-Host '  wrote src/components/MatchLock.tsx'

$content = @'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Chip, Panel } from './ui'
import { setRoundTime } from '../api/bracket'
import { session } from '../lib/session'
import type { Bracket, BracketRound, Match } from '../types'

const toLocalInput = (value: string | null) => {
  if (!value) return ''
  const d = new Date(value)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

const tone = (status: Match['status']) =>
  status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'soon' : 'done'

const label = (status: Match['status']) =>
  status === 'AwaitingResult'
    ? 'Ready'
    : status === 'Done'
      ? 'Final'
      : status === 'Bye'
        ? 'Bye'
        : status === 'Forfeit'
          ? 'Forfeit'
          : 'TBD'

function Side({
  name,
  score,
  winner,
  played,
}: {
  name: string | null
  score: number
  winner: boolean
  played: boolean
}) {
  return (
    <div className="flex items-center justify-between gap-3 py-1">
      <span
        className={[
          'truncate text-sm',
          name ? (winner ? 'text-val-white' : 'text-val-white/70') : 'text-val-muted/60',
          winner ? 'font-semibold' : '',
        ].join(' ')}
      >
        {name ?? 'TBD'}
      </span>
      {played && (
        <span
          className={[
            'font-display text-lg tabular leading-none',
            winner ? 'text-val-red' : 'text-val-muted',
          ].join(' ')}
        >
          {score}
        </span>
      )}
    </div>
  )
}

function MatchCard({ match }: { match: Match }) {
  const played = match.status === 'Done' || match.status === 'Forfeit'
  const empty = !match.teamAName && !match.teamBName

  const body = (
    <Panel
      className={[
        'p-4 transition-all duration-200',
        match.status === 'AwaitingResult' ? 'border-val-red/35' : '',
        empty ? 'opacity-60' : '',
        match.teamAName || match.teamBName ? 'hover:border-val-red/50' : '',
      ].join(' ')}
    >
      <div className="mb-2 flex items-center justify-between gap-2">
        <span className="text-[9px] uppercase tracking-[0.2em] text-val-muted">
          BO{match.bestOf} - M{match.positionInRound}
        </span>
        <Chip tone={tone(match.status)}>{label(match.status)}</Chip>
      </div>

      <div className="divide-y divide-line-soft/60 border-t border-line-soft/60 pt-1">
        <Side
          name={match.teamAName}
          score={match.teamAScore}
          winner={played && match.winnerTeamId === match.teamAId}
          played={played}
        />
        <Side
          name={match.teamBName}
          score={match.teamBScore}
          winner={played && match.winnerTeamId === match.teamBId}
          played={played}
        />
      </div>

      {match.scheduledAt && (
        <p className="mt-2 border-t border-line-soft/60 pt-2 text-[10px] uppercase tracking-[0.16em] text-val-muted">
          {new Date(match.scheduledAt).toLocaleString('en-GB', {
            day: '2-digit',
            month: 'short',
            hour: '2-digit',
            minute: '2-digit',
          })}
        </p>
      )}
    </Panel>
  )

  if (empty) return body

  return (
    <Link to={`/matches/${match.id}`} className="block">
      {body}
    </Link>
  )
}

function RoundColumn({ round, onSaved }: { round: BracketRound; onSaved: () => void }) {
  const isAdmin = session.isAdmin()
  const [editing, setEditing] = useState(false)
  const [value, setValue] = useState(toLocalInput(round.scheduledAt))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function save(next: string | null) {
    setBusy(true)
    setError('')
    try {
      await setRoundTime(round.id, next)
      setEditing(false)
      onSaved()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not save the time.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="w-64 shrink-0">
      <div className="mb-3 border-b border-line-soft pb-2">
        <p className="font-display text-sm uppercase tracking-[0.18em] text-val-white">{round.name}</p>
        <p className="mt-1 text-[10px] uppercase tracking-[0.2em] text-val-muted">
          BO{round.bestOf}
          {round.scheduledAt
            ? ` - ${new Date(round.scheduledAt).toLocaleString('en-GB', {
                day: '2-digit',
                month: 'short',
                hour: '2-digit',
                minute: '2-digit',
              })}`
            : ''}
        </p>

        {isAdmin && round.id > 0 && (
          <div className="mt-2">
            {editing ? (
              <div className="space-y-1">
                <input
                  type="datetime-local"
                  value={value}
                  onChange={(event) => setValue(event.target.value)}
                  className="w-full rounded border border-line bg-ink-deep px-2 py-1 text-[11px] text-val-white"
                />
                <div className="flex gap-2 text-[10px] uppercase tracking-[0.2em]">
                  <button
                    disabled={busy}
                    onClick={() => void save(value ? new Date(value).toISOString() : null)}
                    className="text-val-red disabled:opacity-50"
                  >
                    Save
                  </button>
                  <button disabled={busy} onClick={() => void save(null)} className="text-val-muted">
                    Clear
                  </button>
                  <button
                    disabled={busy}
                    onClick={() => {
                      setEditing(false)
                      setValue(toLocalInput(round.scheduledAt))
                    }}
                    className="text-val-muted"
                  >
                    Cancel
                  </button>
                </div>
                {error && <p className="text-[10px] text-val-red">{error}</p>}
              </div>
            ) : (
              <button
                onClick={() => setEditing(true)}
                className="text-[10px] uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
              >
                {round.scheduledAt ? 'Change round time' : 'Set round time'}
              </button>
            )}
          </div>
        )}
      </div>
      <div className="space-y-3">
        {round.matches.map((match) => (
          <MatchCard key={match.id} match={match} />
        ))}
      </div>
    </div>
  )
}

function Tab({
  active,
  onClick,
  children,
}: {
  active: boolean
  onClick: () => void
  children: React.ReactNode
}) {
  return (
    <button
      onClick={onClick}
      className={[
        'relative -mb-px px-4 py-2.5 font-display text-xs uppercase tracking-[0.18em] transition-colors',
        active ? 'text-val-white' : 'text-val-muted hover:text-val-white',
      ].join(' ')}
    >
      {children}
      {active && <span className="absolute inset-x-0 bottom-0 h-0.5 bg-val-red" />}
    </button>
  )
}

export default function BracketView({ bracket, onSaved }: { bracket: Bracket; onSaved?: () => void }) {
  const afterSave = onSaved ?? (() => window.location.reload())
  const hasLower = bracket.hasLowerBracket && bracket.lowerBracket.length > 0

  const [side, setSide] = useState<'upper' | 'lower'>('upper')
  const [roundId, setRoundId] = useState<number | null>(null)
  const [columns, setColumns] = useState(false)

  const upperRounds: BracketRound[] = bracket.grandFinal
    ? [
        ...bracket.upperBracket,
        {
          id: -1,
          roundNumber: bracket.upperBracket.length + 1,
          name: 'Grand Final',
          isLowerBracket: false,
          bestOf: bracket.grandFinal.bestOf,
          scheduledAt: bracket.grandFinal.scheduledAt,
          matches: [bracket.grandFinal],
        },
      ]
    : bracket.upperBracket

  const rounds = side === 'lower' ? bracket.lowerBracket : upperRounds
  const active =
    rounds.find((r) => r.id === roundId) ??
    rounds.find((r) => r.matches.some((m) => m.status === 'AwaitingResult')) ??
    rounds[0]

  const switchSide = (next: 'upper' | 'lower') => {
    setSide(next)
    setRoundId(null)
  }

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line-soft">
        <div className="flex gap-1">
          <Tab active={side === 'upper'} onClick={() => switchSide('upper')}>
            Upper bracket
          </Tab>
          {hasLower && (
            <Tab active={side === 'lower'} onClick={() => switchSide('lower')}>
              Lower bracket
            </Tab>
          )}
        </div>

        <button
          onClick={() => setColumns((value) => !value)}
          className="mb-1 text-[10px] uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
        >
          {columns ? 'One round at a time' : 'All rounds side by side'}
        </button>
      </div>

      {columns ? (
        <div className="-mx-1 overflow-x-auto pb-2">
          <div className="flex min-w-max gap-4 px-1">
            {rounds.map((round) => (
              <RoundColumn key={round.id} round={round} onSaved={afterSave} />
            ))}
          </div>
        </div>
      ) : (
        <>
          <div className="-mx-1 flex gap-2 overflow-x-auto px-1 pb-1">
            {rounds.map((round) => (
              <button
                key={round.id}
                onClick={() => setRoundId(round.id)}
                className={[
                  'shrink-0 border px-3 py-2 text-left transition-all duration-200',
                  active?.id === round.id
                    ? 'border-val-red bg-surface-2/60'
                    : 'border-line hover:border-val-red/50',
                ].join(' ')}
              >
                <span className="block font-display text-[11px] uppercase tracking-[0.16em] text-val-white">
                  {round.name}
                </span>
                <span className="mt-0.5 block text-[9px] uppercase tracking-[0.2em] text-val-muted">
                  {round.matches.length} {round.matches.length === 1 ? 'match' : 'matches'} - BO{round.bestOf}
                </span>
              </button>
            ))}
          </div>

          {active && (
            <div>
              <div className="mb-3 flex items-center justify-between">
                <p className="font-display text-lg uppercase tracking-[0.14em] text-val-white">
                  {active.name}
                </p>
                {active.scheduledAt && (
                  <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                    {new Date(active.scheduledAt).toLocaleString('en-GB', {
                      day: '2-digit',
                      month: 'short',
                      hour: '2-digit',
                      minute: '2-digit',
                    })}
                  </p>
                )}
              </div>
              <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {active.matches.map((match) => (
                  <MatchCard key={match.id} match={match} />
                ))}
              </div>
            </div>
          )}
        </>
      )}

      <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
        {bracket.teamCount} teams
        {bracket.bracketGeneratedAt
          ? ` - drawn ${new Date(bracket.bracketGeneratedAt).toLocaleDateString('en-GB', {
              day: '2-digit',
              month: 'short',
            })}`
          : ''}
      </p>
    </div>
  )
}

'@
[System.IO.File]::WriteAllText((Join-Path $root 'src/components/BracketView.tsx'), $content)
Write-Host '  wrote src/components/BracketView.tsx'

$content = @'
import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Field, Panel, SectionTitle } from '../components/ui'
import MatchLock from '../components/MatchLock'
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

  // Players wait for the round time; the admin keeps working.
  if (match.isLocked && !isAdmin) {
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
          <Chip tone="soon">{match.status}</Chip>
          <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
            {match.roundName} - BO{match.bestOf}
          </span>
        </div>

        <h1 className="mt-4 text-4xl md:text-5xl">
          {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
        </h1>

        <MatchLock scheduledAt={match.scheduledAt} />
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
[System.IO.File]::WriteAllText((Join-Path $root 'src/pages/MatchPage.tsx'), $content)
Write-Host '  wrote src/pages/MatchPage.tsx'

$content = @'
import { useCallback, useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Panel, SectionTitle } from '../components/ui'
import { getMatch } from '../api/matches'
import { listTeams } from '../api/teams'
import { actVeto, getVeto, startVeto } from '../api/veto'
import MatchLock from '../components/MatchLock'
import { connectMatchRoom } from '../lib/matchChat'
import type { MatchRoomStatus } from '../lib/matchChat'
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
  const [live, setLive] = useState<MatchRoomStatus>('connecting')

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
        const hub = await connectMatchRoom(matchId, { onVetoChanged: () => void load(true), onStatus: setLive })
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

  if (match.isLocked && !isAdmin) {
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
          <Chip tone="soon">Veto</Chip>
          <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
            {match.roundName} - BO{match.bestOf}
          </span>
        </div>

        <h1 className="mt-4 text-4xl md:text-5xl">
          {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
        </h1>

        <MatchLock scheduledAt={match.scheduledAt} />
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

      {live !== 'live' && (
        <p className="mt-3 text-xs uppercase tracking-[0.2em] text-val-muted">
          {live === 'offline'
            ? 'Live updates are off, refresh to see the other captain.'
            : 'Connecting live updates...'}
        </p>
      )}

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
[System.IO.File]::WriteAllText((Join-Path $root 'src/pages/VetoPage.tsx'), $content)
Write-Host '  wrote src/pages/VetoPage.tsx'

$content = @'
import { useEffect, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Panel, SectionTitle } from '../components/ui'
import { approveWithdrawal, rejectWithdrawal } from '../api/teams'
import BracketView from '../components/BracketView'
import { formatDate, formatOf } from '../components/TournamentCard'
import { getTournamentBySlug } from '../api/tournaments'
import { listTeams } from '../api/teams'
import { generateBracket, getBracket, getStandings } from '../api/bracket'
import { listMatches } from '../api/matches'
import { session } from '../lib/session'
import type { Bracket, Match, StandingRow, Team, Tournament } from '../types'

const tabs = ['Overview', 'Bracket', 'Matches', 'Teams'] as const

type Tab = (typeof tabs)[number]

const slugifyTab = (t: Tab) => t.toLowerCase()

export default function TournamentDetailPage() {
  const { slug } = useParams()
  const [params, setParams] = useSearchParams()
  const raw = params.get('tab')
  const tab: Tab = tabs.find((t) => slugifyTab(t) === raw) ?? 'Overview'
  const setTab = (t: Tab) =>
    setParams(t === 'Overview' ? {} : { tab: slugifyTab(t) }, { replace: true })

  const [tournament, setTournament] = useState<Tournament | null>(null)
  const [teams, setTeams] = useState<Team[]>([])
  const [bracket, setBracket] = useState<Bracket | null>(null)
  const [standings, setStandings] = useState<StandingRow[]>([])
  const [matches, setMatches] = useState<Match[]>([])
  const [onlyMine, setOnlyMine] = useState(false)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [bracketError, setBracketError] = useState('')
  const [teamError, setTeamError] = useState('')
  const [reloadKey, setReloadKey] = useState(0)

  useEffect(() => {
    let alive = true
    setLoading(true)
    getTournamentBySlug(slug ?? '')
      .then(async (found) => {
        if (!alive) return
        setTournament(found)
        if (found) {
          const list = await listTeams(found.id)
          if (alive) setTeams(list)

          const drawn = await getBracket(found.id).catch(() => null)
          if (alive) setBracket(drawn?.bracket ?? null)

          const rows = await getStandings(found.id).catch(() => [])
          if (alive) setStandings(rows)

          const played = await listMatches(found.id).catch(() => [] as Match[])
          if (alive) setMatches(played)
        }
      })
      .catch(() => undefined)
      .finally(() => {
        if (alive) setLoading(false)
      })
    return () => {
      alive = false
    }
  }, [slug, reloadKey])

  if (loading) {
    return (
      <div className="mx-auto max-w-6xl px-5 py-20">
        <EmptyState title="Loading" hint="Fetching the tournament." />
      </div>
    )
  }

  if (!tournament) {
    return (
      <div className="mx-auto max-w-6xl px-5 py-20">
        <h1 className="text-4xl">Tournament not found</h1>
        <p className="mt-3 text-val-muted">
          It may have been removed.{' '}
          <Link to="/tournaments" className="text-val-red underline-offset-4 hover:underline">
            Back to tournaments
          </Link>
        </p>
      </div>
    )
  }

  const decideWithdrawal = async (teamId: number, approve: boolean) => {
    setBusy(true)
    setTeamError('')
    try {
      if (approve) await approveWithdrawal(teamId)
      else await rejectWithdrawal(teamId)
      setReloadKey((key) => key + 1)
    } catch (e) {
      setTeamError(e instanceof Error ? e.message : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  const signedIn = Boolean(session.get())
  const isAdmin = session.isAdmin()
  const me = session.get()

  const myTeamIds = me
    ? teams.filter((t) => t.members.some((m) => m.userId === me.id)).map((t) => t.id)
    : []

  const shownMatches =
    onlyMine && myTeamIds.length > 0
      ? matches.filter((m) => (m.teamAId !== null && myTeamIds.includes(m.teamAId)) || (m.teamBId !== null && myTeamIds.includes(m.teamBId)))
      : matches

  const matchesByRound = shownMatches.reduce<Record<string, Match[]>>((groups, match) => {
    const key = `${match.isLowerBracket ? 'Lower' : 'Upper'} / ${match.roundName}`
    groups[key] = [...(groups[key] ?? []), match]
    return groups
  }, {})

  const toneOf = (status: Match['status']): 'live' | 'soon' | 'done' | 'muted' =>
    status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'done' : 'muted'
  const hue = [352, 196, 268, 32][tournament.id % 4]

  return (
    <div>
      <section className="relative overflow-hidden border-b border-line-soft">
        <div
          className="absolute inset-0"
          style={{
            background: `radial-gradient(90% 120% at 10% 0%, hsl(${hue} 70% 40% / 0.35), transparent 60%)`,
          }}
        />
        <div className="absolute inset-0 grid-lines opacity-50" />

        <div className="relative mx-auto max-w-6xl px-5 py-14">
          <Link
            to="/tournaments"
            className="text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
          >
            <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
            All tournaments
          </Link>

          <div className="mt-6 flex flex-wrap items-center gap-3">
            <Chip
              tone={
                tournament.status === 'Running'
                  ? 'live'
                  : tournament.status === 'Registration'
                    ? 'soon'
                    : 'done'
              }
            >
              {tournament.status === 'Running' ? 'Live' : tournament.status}
            </Chip>
            <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
              {formatOf(tournament)}
            </span>
          </div>

          <h1 className="mt-4 text-6xl md:text-7xl">{tournament.name}</h1>

          <div className="mt-8 flex flex-wrap items-end justify-between gap-6 border-t border-line-soft pt-6">
            <div className="flex flex-wrap gap-10">
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Teams</p>
                <p className="font-display text-2xl tabular">{tournament.teamCount}</p>
              </div>
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Registration</p>
                <p className="font-display text-2xl tabular">
                  {formatDate(tournament.registrationOpenAt)} - {formatDate(tournament.registrationCloseAt)}
                </p>
              </div>
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Format</p>
                <p className="font-display text-2xl">{formatOf(tournament)}</p>
              </div>
            </div>

            {tournament.registrationOpen ? (
              <Button to={signedIn ? `/team?tournament=${tournament.id}` : '/login'} size="md">
                Register team
              </Button>
            ) : (
              <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
                {tournament.status === 'Registration' ? 'Registration closed' : 'Registration not open'}
              </span>
            )}
          </div>
        </div>
      </section>

      <div className="mx-auto max-w-6xl px-5 py-10">
        <div className="flex gap-2 border-b border-line-soft">
          {tabs.map((t) => (
            <button
              key={t}
              onClick={() => setTab(t)}
              className={[
                'relative -mb-px px-4 py-3 font-display text-sm uppercase tracking-[0.18em] transition-colors',
                tab === t ? 'text-val-white' : 'text-val-muted hover:text-val-white',
              ].join(' ')}
            >
              {t}
              {tab === t && <span className="absolute inset-x-0 bottom-0 h-0.5 bg-val-red" />}
            </button>
          ))}
        </div>

        <div className="mt-8">
          {tab === 'Overview' && (
            <div className="grid gap-6 lg:grid-cols-[1.4fr_1fr]">
              <div>
                <SectionTitle label="Bracket" title="Drawn when registration closes" />
                <Panel className="mt-4 p-6">
                  <p className="text-sm text-val-muted">
                    {tournament.bracketGeneratedAt
                      ? `Bracket generated on ${formatDate(tournament.bracketGeneratedAt)}.`
                      : 'The bracket is drawn at random once registration closes.'}
                  </p>
                </Panel>
              </div>

              <div>
                <SectionTitle label="Rules" title="The short version" />
                <Panel className="mt-4 p-6">
                  <ul className="space-y-3 text-sm text-val-muted">
                    {[
                      'Five players per team, one team per player per tournament.',
                      'Veto starts only with exactly seven active maps.',
                      'The admin enters the score from the uploaded screenshot.',
                      'Rosters lock when registration closes.',
                    ].map((rule) => (
                      <li key={rule} className="flex gap-3">
                        <span className="mt-2 h-1 w-1 shrink-0 bg-val-red" />
                        {rule}
                      </li>
                    ))}
                  </ul>
                </Panel>
              </div>
            </div>
          )}

          {tab === 'Bracket' && (
            <div className="space-y-10">
              {bracketError && <p className="text-sm text-val-red">{bracketError}</p>}

              {!bracket || bracket.upperBracket.length === 0 ? (
                <div className="space-y-4">
                  <EmptyState
                    title="Not drawn yet"
                    hint="The bracket is drawn at random once registration closes."
                  />
                  {isAdmin && (
                    <Button
                      disabled={busy}
                      onClick={async () => {
                        setBusy(true)
                        setBracketError('')
                        try {
                          await generateBracket(tournament.id, false)
                          const fresh = await getBracket(tournament.id)
                          setBracket(fresh.bracket)
                        } catch (e) {
                          setBracketError(e instanceof Error ? e.message : 'Could not draw the bracket.')
                        } finally {
                          setBusy(false)
                        }
                      }}
                    >
                      Draw the bracket
                    </Button>
                  )}
                </div>
              ) : (
                <>
                  {isAdmin && (
                    <div className="flex flex-wrap items-center gap-3">
                      <Button
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Redraw the whole bracket? This only works while no match has been played.')) return
                          setBusy(true)
                          setBracketError('')
                          try {
                            await generateBracket(tournament.id, true)
                            const fresh = await getBracket(tournament.id)
                            setBracket(fresh.bracket)
                          } catch (e) {
                            setBracketError(e instanceof Error ? e.message : 'Could not redraw the bracket.')
                          } finally {
                            setBusy(false)
                          }
                        }}
                      >
                        Redraw
                      </Button>
                      <span className="text-xs text-val-muted">
                        Redrawing is refused once a match has been played.
                      </span>
                    </div>
                  )}

                  <BracketView
                    bracket={bracket}
                    onSaved={async () => {
                      const fresh = await getBracket(tournament.id).catch(() => null)
                      if (fresh?.bracket) setBracket(fresh.bracket)
                    }}
                  />
                </>
              )}

              {standings.length > 0 && (
                <div>
                  <SectionTitle label="Standings" title="From confirmed results" />
                  <Panel className="mt-4 overflow-x-auto">
                    <table className="w-full text-sm">
                      <thead>
                        <tr className="border-b border-line-soft text-left text-[10px] uppercase tracking-[0.2em] text-val-muted">
                          <th className="px-4 py-3">Team</th>
                          <th className="px-3 py-3 text-center">P</th>
                          <th className="px-3 py-3 text-center">W</th>
                          <th className="px-3 py-3 text-center">L</th>
                          <th className="px-3 py-3 text-center">Maps</th>
                        </tr>
                      </thead>
                      <tbody>
                        {standings.map((row) => (
                          <tr key={row.teamId} className="border-b border-line-soft/60 last:border-0">
                            <td className="px-4 py-3">{row.teamName}</td>
                            <td className="px-3 py-3 text-center tabular text-val-muted">{row.played}</td>
                            <td className="px-3 py-3 text-center tabular">{row.wins}</td>
                            <td className="px-3 py-3 text-center tabular text-val-muted">{row.losses}</td>
                            <td className="px-3 py-3 text-center tabular text-val-muted">
                              {row.mapWins}-{row.mapLosses}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </Panel>
                </div>
              )}
            </div>
          )}

          {tab === 'Matches' && (
            matches.length === 0 ? (
              <EmptyState title="No matches yet" hint="They show up here once the bracket is drawn." />
            ) : (
              <div>
                {signedIn && myTeamIds.length > 0 && (
                  <div className="mb-6 flex flex-wrap items-center gap-3">
                    <button
                      onClick={() => setOnlyMine(false)}
                      className={`px-3 py-1.5 font-display text-[10px] uppercase tracking-[0.2em] ${onlyMine ? 'text-val-muted hover:text-val-white' : 'bg-val-red text-ink-deep'}`}
                    >
                      All matches
                    </button>
                    <button
                      onClick={() => setOnlyMine(true)}
                      className={`px-3 py-1.5 font-display text-[10px] uppercase tracking-[0.2em] ${onlyMine ? 'bg-val-red text-ink-deep' : 'text-val-muted hover:text-val-white'}`}
                    >
                      My matches
                    </button>
                  </div>
                )}

                {shownMatches.length === 0 && (
                  <EmptyState title="Nothing for your team yet" hint="Your matches appear here once they are drawn." />
                )}

                <div className="space-y-8">
                  {Object.entries(matchesByRound).map(([round, list]) => (
                    <section key={round}>
                      <SectionTitle label={round.split(' / ')[0]} title={round.split(' / ')[1]} />
                      <div className="mt-3 space-y-2">
                        {list.map((match) => (
                          <Link key={match.id} to={`/matches/${match.id}`} className="block">
                            <Panel className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 transition-colors hover:border-val-red/60">
                              <div className="flex min-w-0 items-center gap-3">
                                <span className="font-display text-sm tabular text-val-muted">
                                  M{match.positionInRound}
                                </span>
                                <span className="truncate text-sm">
                                  <span className={match.winnerTeamId === match.teamAId && match.winnerTeamId !== null ? 'text-val-white' : 'text-val-white/75'}>
                                    {match.teamAName ?? 'TBD'}
                                  </span>
                                  <span className="mx-2 font-display text-val-muted">
                                    {match.status === 'Done' || match.status === 'Forfeit'
                                      ? `${match.teamAScore} - ${match.teamBScore}`
                                      : 'vs'}
                                  </span>
                                  <span className={match.winnerTeamId === match.teamBId && match.winnerTeamId !== null ? 'text-val-white' : 'text-val-white/75'}>
                                    {match.teamBName ?? 'TBD'}
                                  </span>
                                </span>
                              </div>

                              <div className="flex items-center gap-3">
                                <span className="text-[10px] uppercase tracking-[0.16em] text-val-muted">
                                  BO{match.bestOf}
                                  {match.scheduledAt ? ` - ${formatDate(match.scheduledAt)}` : ''}
                                </span>
                                <Chip tone={toneOf(match.status)}>{match.status}</Chip>
                              </div>
                            </Panel>
                          </Link>
                        ))}
                      </div>
                    </section>
                  ))}
                </div>
              </div>
            )
          )}

          {tab === 'Teams' && (
            teamError ? (
              <p className="text-sm text-val-red">{teamError}</p>
            ) : teams.length === 0 ? (
              <EmptyState title="No teams yet" hint="The first team to register shows up here." />
            ) : (
              <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
                {teams.map((team) => (
                  <Panel key={team.id} className="p-5">
                    <div className="flex items-start justify-between">
                      <div>
                        <p className="font-display text-xl">{team.name}</p>
                      </div>
                      <span className="font-display text-2xl text-val-muted tabular">
                        {team.memberCount}/{team.maxMembers}
                      </span>
                    </div>

                    {team.status !== 'Registered' && team.status !== 'Incomplete' && (
                      <p className="mt-2 text-[10px] uppercase tracking-[0.2em] text-val-red">
                        {team.status === 'WithdrawalRequested' ? 'Withdrawal waiting' : 'Withdrawn'}
                      </p>
                    )}

                    {isAdmin && team.status === 'WithdrawalRequested' && (
                      <div className="mt-3 flex gap-2">
                        <Button
                          size="sm"
                          disabled={busy}
                          onClick={() => void decideWithdrawal(team.id, true)}
                        >
                          Approve
                        </Button>
                        <Button
                          size="sm"
                          variant="ghost"
                          disabled={busy}
                          onClick={() => void decideWithdrawal(team.id, false)}
                        >
                          Reject
                        </Button>
                      </div>
                    )}
                    <ul className="mt-4 space-y-1.5 border-t border-line-soft pt-3 text-xs text-val-white/55">
                      {team.members.map((player) => (
                        <li key={player.userId} className="flex items-center justify-between">
                          <span className={player.role === 'Captain' ? 'text-val-white' : ''}>
                            {player.userName}
                          </span>
                          {player.role === 'Captain' && (
                            <span className="text-[9px] uppercase tracking-[0.2em] text-val-red">
                              Captain
                            </span>
                          )}
                        </li>
                      ))}
                    </ul>
                  </Panel>
                ))}
              </div>
            )
          )}
        </div>
      </div>
    </div>
  )
}

'@
[System.IO.File]::WriteAllText((Join-Path $root 'src/pages/TournamentDetailPage.tsx'), $content)
Write-Host '  wrote src/pages/TournamentDetailPage.tsx'

Write-Host ''
Write-Host 'Done. Restart the dev server if it is running, then reload.'
