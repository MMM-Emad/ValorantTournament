# Valorant 5v5 - frontend: team withdrawal
# Put this file in the repo root or in client\ and run it. It targets the client folder
# automatically when it sees the solution next to it.
#
# Writes three files: src/api/teams.ts, src/pages/TeamPage.tsx, src/pages/TournamentDetailPage.tsx
# Run it together with the backend file (backend-withdraw.txt), then: npm run build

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

Write-Utf8File 'src/api/teams.ts' @'
import { del, get, post, put } from './http'
import type { Invite, InviteList, InviteResult, Team, TeamList, TeamResult } from '../types'

export async function listTeams(tournamentId: number): Promise<Team[]> {
  const result = await get<TeamList>(`/api/team/tournament/${tournamentId}`)
  return result?.teams ?? []
}

export async function getTeam(id: number): Promise<Team | null> {
  const result = await get<TeamResult>(`/api/team/${id}`)
  return result?.team ?? null
}

export async function listMyTeams(): Promise<Team[]> {
  const result = await get<TeamList>('/api/team/mine')
  return result?.teams ?? []
}

export async function createTeam(tournamentId: number, name: string): Promise<Team | null> {
  const result = await post<TeamResult>('/api/team', { tournamentId, name })
  return result?.team ?? null
}

export async function updateTeam(id: number, name: string) {
  return put<unknown>(`/api/team/${id}`, { name })
}

export async function deleteTeam(id: number) {
  return del<unknown>(`/api/team/${id}`)
}

export async function listTeamInvites(teamId: number): Promise<Invite[]> {
  const result = await get<InviteList>(`/api/team/${teamId}/invites`)
  return result?.invites ?? []
}

export async function listMyInvites(): Promise<Invite[]> {
  const result = await get<InviteList>('/api/team/invites/mine')
  return result?.invites ?? []
}

export async function invitePlayer(teamId: number, target: { email?: string; riotId?: string }) {
  return post<InviteResult>(`/api/team/${teamId}/invites`, target)
}

export async function acceptInvite(inviteId: number) {
  return post<InviteResult>(`/api/team/invites/${inviteId}/accept`)
}

export async function declineInvite(inviteId: number) {
  return post<InviteResult>(`/api/team/invites/${inviteId}/decline`)
}

export async function cancelInvite(inviteId: number) {
  return del<unknown>(`/api/team/invites/${inviteId}`)
}

export async function removeMember(teamId: number, userId: string) {
  return del<TeamResult>(`/api/team/${teamId}/members/${userId}`)
}

export async function leaveTeam(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/leave`)
}

export async function withdrawTeam(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/withdraw`)
}

export async function approveWithdrawal(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/withdraw/approve`)
}

export async function rejectWithdrawal(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/withdraw/reject`)
}

'@

Write-Utf8File 'src/pages/TeamPage.tsx' @'
import { useCallback, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Alert } from '../components/AuthShell'
import { Button, EmptyState, Field, Panel, SectionTitle } from '../components/ui'
import { listTournaments } from '../api/tournaments'
import {
  acceptInvite,
  cancelInvite,
  createTeam,
  declineInvite,
  deleteTeam,
  invitePlayer,
  leaveTeam,
  withdrawTeam,
  listMyInvites,
  listMyTeams,
  listTeamInvites,
  removeMember,
} from '../api/teams'
import { session } from '../lib/session'
import type { Invite, Team, Tournament } from '../types'

export default function TeamPage() {
  const [params] = useSearchParams()
  const user = session.get()

  const [teams, setTeams] = useState<Team[]>([])
  const [invites, setInvites] = useState<Invite[]>([])
  const [openTournaments, setOpenTournaments] = useState<Tournament[]>([])
  const [teamInvites, setTeamInvites] = useState<Record<number, Invite[]>>({})
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const [tournamentId, setTournamentId] = useState(params.get('tournament') ?? '')
  const [name, setName] = useState('')
  const [inviteTarget, setInviteTarget] = useState('')

  const refresh = useCallback(async () => {
    try {
      const [mine, incoming, open] = await Promise.all([
        listMyTeams(),
        listMyInvites(),
        listTournaments('Registration'),
      ])
      setTeams(mine)
      setInvites(incoming.filter((i) => i.status === 'Pending'))
      setOpenTournaments(open)

      const captainOf = mine.filter((t) => t.captainUserId === user?.id)
      const lists = await Promise.all(captainOf.map((t) => listTeamInvites(t.id)))
      const map: Record<number, Invite[]> = {}
      captainOf.forEach((t, i) => {
        map[t.id] = lists[i].filter((inv) => inv.status === 'Pending')
      })
      setTeamInvites(map)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not load your team.')
    } finally {
      setLoading(false)
    }
  }, [user?.id])

  useEffect(() => {
    void refresh()
  }, [refresh])

  async function run(action: () => Promise<unknown>, done: string) {
    setError('')
    setNotice('')
    setBusy(true)
    try {
      await action()
      setNotice(done)
      await refresh()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  async function onCreate(event: React.FormEvent) {
    event.preventDefault()
    if (!tournamentId) {
      setError('Pick a tournament first.')
      return
    }
    await run(() => createTeam(Number(tournamentId), name.trim()), 'Team created.')
    setName('')
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-16">
        <EmptyState title="Loading" hint="Fetching your team." />
      </div>
    )
  }

  return (
    <div className="mx-auto max-w-5xl px-5 py-14">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">My team</p>
      </div>
      <h1 className="mt-5 text-5xl">Your team</h1>

      {error && (
        <div className="mt-6">
          <Alert>{error}</Alert>
        </div>
      )}
      {notice && (
        <div className="mt-6">
          <Alert tone="success">{notice}</Alert>
        </div>
      )}

      {invites.length > 0 && (
        <section className="mt-10">
          <SectionTitle label="Invites" title="Waiting on you" />
          <div className="mt-4 space-y-3">
            {invites.map((invite) => (
              <Panel key={invite.id} className="flex flex-wrap items-center justify-between gap-4 p-5">
                <div>
                  <p className="font-display text-xl">
                    {invite.teamName}
                  </p>
                  <p className="mt-1 text-xs uppercase tracking-[0.18em] text-val-muted">
                    {invite.tournamentName}
                  </p>
                </div>
                <div className="flex gap-2">
                  <Button
                    size="sm"
                    disabled={busy}
                    onClick={() => run(() => acceptInvite(invite.id), 'You joined the team.')}
                  >
                    Accept
                  </Button>
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => declineInvite(invite.id), 'Invite declined.')}
                  >
                    Decline
                  </Button>
                </div>
              </Panel>
            ))}
          </div>
        </section>
      )}

      {teams.map((team) => {
        const isCaptain = team.captainUserId === user?.id
        const pending = teamInvites[team.id] ?? []
        const empty = team.maxMembers - team.memberCount

        return (
          <section key={team.id} className="mt-10">
            <SectionTitle label={team.tournamentName} title={team.name} />

            <Panel className="mt-4 p-6">
              <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line-soft pb-4">
                <p className="text-xs uppercase tracking-[0.2em] text-val-muted">
                  {team.memberCount} / {team.maxMembers} players
                  {team.memberCount < team.minMembers && (
                    <span className="ml-2 text-val-muted/70">
                      {team.minMembers - team.memberCount} more to register
                    </span>
                  )}
                </p>
                <p className="text-xs uppercase tracking-[0.2em] text-val-muted">
                  {team.status === 'WithdrawalRequested' ? 'Withdrawal waiting for the admin' : team.status}
                </p>
              </div>

              <ul className="mt-4 space-y-2">
                {team.members.map((player) => (
                  <li key={player.userId} className="flex items-center justify-between text-sm">
                    <span>
                      <span className={player.role === 'Captain' ? 'text-val-white' : 'text-val-white/70'}>
                        {player.userName}
                      </span>
                      <span className="ml-2 text-xs text-val-muted">{player.riotId}</span>
                    </span>
                    <span className="flex items-center gap-3">
                      <span className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                        {player.role}
                      </span>
                      {isCaptain && player.userId !== user?.id && (
                        <button
                          className="text-[10px] uppercase tracking-[0.2em] text-val-red hover:underline"
                          disabled={busy}
                          onClick={() =>
                            run(() => removeMember(team.id, player.userId), 'Player removed.')
                          }
                        >
                          Remove
                        </button>
                      )}
                    </span>
                  </li>
                ))}
                {Array.from({ length: Math.max(0, empty) }).map((_, i) => (
                  <li key={`slot-${i}`} className="text-sm text-val-muted/50">
                    Empty slot
                  </li>
                ))}
              </ul>

              {isCaptain && team.inviteSlotsLeft > 0 && (
                <form
                  className="mt-6 flex flex-wrap items-end gap-3 border-t border-line-soft pt-5"
                  onSubmit={(e) => {
                    e.preventDefault()
                    const value = inviteTarget.trim()
                    if (!value) return
                    const target = value.includes('@') ? { email: value } : { riotId: value }
                    void run(async () => {
                      await invitePlayer(team.id, target)
                      setInviteTarget('')
                    }, target.email ? 'Invite sent to that email.' : 'Invite sent.')
                  }}
                >
                  <div className="min-w-56 flex-1">
                    <Field
                      label="Invite by email or Riot ID"
                      required
                      maxLength={256}
                      placeholder="player@example.com or Player#1234"
                      value={inviteTarget}
                      onChange={(e) => setInviteTarget(e.target.value)}
                    />
                  </div>
                  <Button type="submit" size="sm" disabled={busy}>
                    Send invite
                  </Button>
                </form>
              )}

              {isCaptain && (
                <p className="mt-3 text-xs text-val-muted">
                  {team.inviteSlotsLeft} of {team.maxMembers - team.memberCount} invite slots left.
                  {' '}An email invite works even before they sign up.
                </p>
              )}

              {isCaptain && team.inviteSlotsLeft === 0 && (
                <p className="mt-3 text-xs text-val-muted">
                  All invite slots are used. Cancel a pending invite to send another one.
                </p>
              )}

              {isCaptain && pending.length > 0 && (
                <div className="mt-5 border-t border-line-soft pt-5">
                  <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Pending</p>
                  <ul className="mt-3 space-y-2 text-sm">
                    {pending.map((invite) => (
                      <li key={invite.id} className="flex items-center justify-between">
                        <span className="text-val-white/70">
                          {invite.invitedEmail ?? invite.invitedRiotId}
                          {invite.invitedEmail && !invite.invitedUserName && (
                            <span className="ml-2 text-[10px] uppercase tracking-[0.2em] text-val-muted">
                              not signed up yet
                            </span>
                          )}
                        </span>
                        <button
                          className="text-[10px] uppercase tracking-[0.2em] text-val-red hover:underline"
                          disabled={busy}
                          onClick={() => run(() => cancelInvite(invite.id), 'Invite cancelled.')}
                        >
                          Cancel
                        </button>
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              <div className="mt-6 flex flex-wrap gap-2 border-t border-line-soft pt-5">
                {isCaptain ? (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => deleteTeam(team.id), 'Team removed.')}
                  >
                    Remove team
                  </Button>
                ) : (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => leaveTeam(team.id), 'You left the team.')}
                  >
                    Leave team
                  </Button>
                )}
                {isCaptain && team.status === 'Registered' && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() =>
                      run(
                        () => withdrawTeam(team.id),
                        'Withdrawal requested. The admin has to approve it.',
                      )
                    }
                  >
                    Withdraw
                  </Button>
                )}
                <Button to={`/tournaments/${team.tournamentId}`} size="sm" variant="ghost">
                  Tournament
                </Button>
              </div>
            </Panel>
          </section>
        )
      })}

      {teams.length === 0 && (
        <section className="mt-10">
          <SectionTitle label="New team" title="Start a team" />
          <Panel className="mt-4 p-6">
            {openTournaments.length === 0 ? (
              <p className="text-sm text-val-muted">
                No tournament has registration open right now.{' '}
                <Link to="/tournaments" className="text-val-red hover:underline">
                  See the schedule
                </Link>
              </p>
            ) : (
              <form onSubmit={onCreate} className="grid gap-5 sm:grid-cols-2">
                <div className="sm:col-span-2">
                  <label className="block">
                    <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">
                      Tournament
                    </span>
                    <select
                      value={tournamentId}
                      onChange={(e) => setTournamentId(e.target.value)}
                      className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
                    >
                      <option value="">Pick one</option>
                      {openTournaments.map((t) => (
                        <option key={t.id} value={t.id}>
                          {t.name}
                        </option>
                      ))}
                    </select>
                  </label>
                </div>

                <Field
                  label="Team name"
                  required
                  maxLength={50}
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  placeholder="Team name"
                />

                <div className="sm:col-span-2">
                  <Button type="submit" size="lg" disabled={busy}>
                    Create team
                  </Button>
                </div>
              </form>
            )}
          </Panel>
        </section>
      )}
    </div>
  )
}

'@

Write-Utf8File 'src/pages/TournamentDetailPage.tsx' @'
import { useEffect, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Panel, SectionTitle } from '../components/ui'
import { approveWithdrawal, rejectWithdrawal } from '../api/teams'
import BracketView from '../components/BracketView'
import { formatDate, formatOf } from '../components/TournamentCard'
import { getTournamentBySlug } from '../api/tournaments'
import { listTeams } from '../api/teams'
import { generateBracket, getBracket, getStandings } from '../api/bracket'
import { session } from '../lib/session'
import type { Bracket, StandingRow, Team, Tournament } from '../types'

const tabs = ['Overview', 'Bracket', 'Teams'] as const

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

                  <BracketView bracket={bracket} />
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

Write-Host 'Done. Run: npm run build'
