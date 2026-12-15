import { useCallback, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Alert } from '../components/AuthShell'
import { Button, EmptyState, Field, Panel, SectionTitle } from '../components/ui'
import { listTournaments } from '../api/tournaments'
import {
  createTeam,
  deleteTeam,
  invitePlayer,
  leaveTeam,
  withdrawTeam,
  listMyTeams,
  removeMember,
} from '../api/teams'
import { session } from '../lib/session'
import type { Team, Tournament } from '../types'

export default function TeamPage() {
  const [params] = useSearchParams()
  const user = session.get()

  const [teams, setTeams] = useState<Team[]>([])
  const [openTournaments, setOpenTournaments] = useState<Tournament[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const [tournamentId, setTournamentId] = useState(params.get('tournament') ?? '')
  const [name, setName] = useState('')
  const [inviteTarget, setInviteTarget] = useState('')

  const refresh = useCallback(async () => {
    try {
      const [mine, open] = await Promise.all([listMyTeams(), listTournaments('Registration')])
      setTeams(mine)
      setOpenTournaments(open)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not load your team.')
    } finally {
      setLoading(false)
    }
  }, [])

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
      <div className="mt-5 flex flex-wrap items-end justify-between gap-4">
        <h1 className="text-5xl">Your team</h1>
        <Button to="/invites" size="sm" variant="quiet">
          Manage invites
        </Button>
      </div>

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

      {teams.map((team) => {
        const isCaptain = team.captainUserId === user?.id
        // Once the tournament leaves registration the roster is frozen.
        const rosterOpen = team.tournamentStatus === 'Registration'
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
                      {isCaptain && rosterOpen && player.userId !== user?.id && (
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
                  All invite slots are used. Cancel a pending invite on the{' '}
                  <Link to="/invites" className="text-val-red hover:underline">
                    invites page
                  </Link>{' '}
                  to send another one.
                </p>
              )}

              <div className="mt-6 flex flex-wrap gap-2 border-t border-line-soft pt-5">
                {!rosterOpen && (
                  <p className="w-full text-xs text-val-muted">
                    The roster is locked because the tournament has started. No adding, removing or leaving.
                  </p>
                )}
                {isCaptain && rosterOpen && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => deleteTeam(team.id), 'Team removed.')}
                  >
                    Remove team
                  </Button>
                )}
                {!isCaptain && rosterOpen && (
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
