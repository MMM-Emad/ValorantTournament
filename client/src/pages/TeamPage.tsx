import { useCallback, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Alert } from '../components/AuthShell'
import { Button, Field, Panel, PanelSkeleton, SectionTitle, Skeleton, SkeletonRegion } from '../components/ui'
import { listTournaments } from '../api/tournaments'
import {
  createTeam,
  deleteTeam,
  invitePlayer,
  joinTeamByCode,
  leaveTeam,
  rotateJoinCode,
  updateTeam,
  withdrawTeam,
  listMyTeams,
  removeMember,
  transferCaptain,
} from '../api/teams'
import { session, useSession } from '../lib/session'
import { toast } from '../lib/toast'
import type { Team, Tournament } from '../types'

export default function TeamPage() {
  const [params] = useSearchParams()
  const user = useSession()
  const signedIn = Boolean(user)

  const [teams, setTeams] = useState<Team[]>([])
  const [openTournaments, setOpenTournaments] = useState<Tournament[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const [tournamentId, setTournamentId] = useState(params.get('tournament') ?? '')
  const [name, setName] = useState('')
  const [inviteTargets, setInviteTargets] = useState<Record<number, string>>({})
  const [joinCode, setJoinCode] = useState('')
  // Which team's name is being edited, and the draft for it. Keyed by team
  // id so several teams on the page never share one editing state.
  const [editingTeamId, setEditingTeamId] = useState<number | null>(null)
  const [nameDraft, setNameDraft] = useState('')

  // One team per tournament, not one team ever: creating and joining by code
  // stay available for any open tournament the player is not in yet.
  const joinableTournaments = openTournaments.filter(
    (t) => t.registrationOpen && !teams.some((mine) => mine.tournamentId === t.id),
  )
  const canJoinWithCode = teams.length === 0 || joinableTournaments.length > 0

  const refresh = useCallback(async () => {
    // Signed out there is nothing to fetch: the page shows the sign in panel.
    if (!session.get()) {
      setLoading(false)
      return
    }
    try {
      const [mine, open] = await Promise.all([listMyTeams(), listTournaments('Registration')])
      setTeams(mine)
      setOpenTournaments(open)
      // A stale ?tournament= (closed, drawn, or already joined) must not
      // sit invisibly in the select and submit against the wrong event.
      setTournamentId((current) =>
        open.some(
          (t) =>
            String(t.id) === current &&
            t.registrationOpen &&
            !mine.some((team) => team.tournamentId === t.id),
        )
          ? current
          : '',
      )
      setError('')
    } catch (err) {
      setError(
        (err instanceof Error ? err.message : 'Could not load your team.') +
          ' What you see may be out of date; refresh before acting.',
      )
    } finally {
      setLoading(false)
    }
  }, [])

  const userId = user?.id
  const [loadedForUserId, setLoadedForUserId] = useState(userId)
  if (loadedForUserId !== userId) {
    // A different account in another tab: drop the previous player's teams
    // before fetching this one's.
    setLoadedForUserId(userId)
    setTeams([])
    setOpenTournaments([])
    setLoading(true)
  }
  useEffect(() => {
    void refresh()
  }, [refresh, userId])

  async function copyCode(team: Team) {
    if (!team.joinCode) return
    try {
      await navigator.clipboard.writeText(team.joinCode)
    } catch {
      const area = document.createElement('textarea')
      area.value = team.joinCode
      area.setAttribute('readonly', '')
      area.style.position = 'fixed'
      area.style.opacity = '0'
      document.body.appendChild(area)
      area.select()
      document.execCommand('copy')
      document.body.removeChild(area)
    }
    toast.success('Join code copied.')
  }

  function onJoin(event: React.FormEvent) {
    event.preventDefault()
    if (busy) return
    const code = joinCode.trim()
    if (!code) {
      setError('Enter the join code your captain gave you.')
      return
    }
    void (async () => {
      const joined = await run(async () => {
        await joinTeamByCode(code)
        setJoinCode('')
      }, 'You joined the team.')
      if (joined) {
        // The join form sits below the team list, so bring the team the
        // player just joined into view to show it worked.
        requestAnimationFrame(() => {
          document
            .getElementById('my-teams')
            ?.scrollIntoView({ behavior: 'smooth', block: 'start' })
        })
      }
    })()
  }

  async function run(action: () => Promise<unknown>, done: string) {
    if (busy) return false
    setError('')
    setBusy(true)
    try {
      await action()
      toast.success(done)
      await refresh()
      return true
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'That did not work.')
      return false
    } finally {
      setBusy(false)
    }
  }

  async function onCreate(event: React.FormEvent) {
    event.preventDefault()
    if (busy) return
    if (!tournamentId) {
      setError('Pick a tournament first.')
      return
    }
    if (await run(() => createTeam(Number(tournamentId), name.trim()), 'Team created.')) {
      setName('')
      setTournamentId('')
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-14">
        <SkeletonRegion label="Loading your team">
          <Skeleton className="h-3 w-24" />
          <Skeleton className="mt-5 h-11 w-64" />
          <div className="mt-10">
            <Skeleton className="h-8 w-56" />
            <PanelSkeleton lines={5} className="mt-4" />
          </div>
        </SkeletonRegion>
      </div>
    )
  }

  if (!signedIn) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-14">
        <div className="flex items-center gap-3">
          <span className="h-px w-10 bg-val-red" />
          <p className="label">My team</p>
        </div>
        <h1 className="mt-5 text-5xl">Your team</h1>

        <section className="mt-10">
          <SectionTitle label="Sign in" title="Sign in to see your team" />
          <Panel className="mt-4 p-6">
            <p className="max-w-[540px] text-sm leading-relaxed text-val-muted">
              Teams, rosters and join codes belong to an account. Sign in to see the team you are on,
              or create an account and join one with a code.
            </p>
            <div className="mt-6 flex flex-wrap gap-3">
              <Button to="/login" size="sm">
                Sign in
              </Button>
              <Button to="/register" size="sm" variant="ghost">
                Create account
              </Button>
            </div>
          </Panel>
        </section>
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
      <div id="my-teams" className="scroll-mt-24">
      {teams.map((team) => {
        const isCaptain = team.captainUserId === user?.id
        // The API decides: registration has to be open right now, not just the status saying so.
        // A team on its way out is frozen in the API; mirror that here so
        // no control is offered that only answers with an error toast.
        const rosterOpen =
          team.tournamentStatus === 'Registration' &&
          team.registrationOpen &&
          team.status !== 'Withdrawn' &&
          team.status !== 'WithdrawalRequested'
        const empty = team.maxMembers - team.memberCount

        return (
          <section key={team.id} className="mt-10">
            <SectionTitle label={team.tournamentName} title={team.name} />

            {isCaptain && rosterOpen && editingTeamId !== team.id && (
              <button
                className="mt-2 text-[12px] font-bold uppercase tracking-[0.14em] text-val-red hover:underline"
                disabled={busy}
                onClick={() => {
                  setEditingTeamId(team.id)
                  setNameDraft(team.name)
                }}
              >
                Edit team name
              </button>
            )}

            {isCaptain && rosterOpen && editingTeamId === team.id && (
              <form
                className="mt-3 flex flex-wrap items-end gap-3"
                onSubmit={(event) => {
                  event.preventDefault()
                  void (async () => {
                    const renamed = await run(
                      () => updateTeam(team.id, nameDraft.trim()),
                      'Team name updated.',
                    )
                    if (renamed) setEditingTeamId(null)
                  })()
                }}
              >
                <div className="min-w-56 flex-1">
                  <Field
                    label="Team name"
                    required
                    maxLength={50}
                    value={nameDraft}
                    onChange={(e) => setNameDraft(e.target.value)}
                    placeholder="Team name"
                  />
                </div>
                <Button
                  type="submit"
                  size="sm"
                  disabled={busy || !nameDraft.trim() || nameDraft.trim() === team.name}
                >
                  Save name
                </Button>
                <Button
                  type="button"
                  size="sm"
                  variant="ghost"
                  disabled={busy}
                  onClick={() => setEditingTeamId(null)}
                >
                  Cancel
                </Button>
              </form>
            )}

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
                      <span className="text-[12px] uppercase tracking-[0.2em] text-val-muted">
                        {player.role}
                      </span>
                      {isCaptain &&
                        team.status !== 'Withdrawn' &&
                        team.tournamentStatus !== 'Finished' &&
                        player.userId !== user?.id && (
                        <button
                          className="text-[12px] uppercase tracking-[0.2em] text-val-muted hover:text-val-white hover:underline"
                          disabled={busy}
                          onClick={() => {
                            if (
                              window.confirm(
                                `Make ${player.userName} the captain? Only the captain can act in the veto and match chat.`,
                              )
                            ) {
                              run(
                                () => transferCaptain(team.id, player.userId),
                                'Captaincy handed over.',
                              )
                            }
                          }}
                        >
                          Make captain
                        </button>
                      )}
                      {isCaptain && rosterOpen && player.userId !== user?.id && (
                        <button
                          className="text-[12px] uppercase tracking-[0.2em] text-val-red hover:underline"
                          disabled={busy}
                          onClick={() => {
                            if (window.confirm(`Remove ${player.userName} from ${team.name}?`))
                              run(() => removeMember(team.id, player.userId), 'Player removed.')
                          }}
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

              {isCaptain && rosterOpen && (
                <div className="mt-6 border-t border-line-soft pt-5">
                  <p className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">
                    Join code
                  </p>
                  <div className="mt-3 flex flex-wrap items-center gap-3">
                    <code className="border border-line bg-ink-2 px-4 py-2 font-display text-[16px] font-bold tracking-[0.28em] text-val-white">
                      {team.joinCode || '--------'}
                    </code>
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={!team.joinCode}
                      onClick={() => void copyCode(team)}
                    >
                      Copy
                    </Button>
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy || !rosterOpen}
                      onClick={() => run(() => rotateJoinCode(team.id), 'New join code generated.')}
                    >
                      New code
                    </Button>
                  </div>
                  <p className="mt-3 text-xs text-val-muted">
                    Anyone signed in can join this team with the code while registration is open.
                  </p>
                </div>
              )}

              {isCaptain && rosterOpen && team.inviteSlotsLeft > 0 && (
                <form
                  className="mt-6 flex flex-wrap items-end gap-3 border-t border-line-soft pt-5"
                  onSubmit={(e) => {
                    e.preventDefault()
                    const riotId = (inviteTargets[team.id] ?? '').trim()
                    if (!riotId) return
                    void run(async () => {
                      await invitePlayer(team.id, { riotId })
                      setInviteTargets((prev) => ({ ...prev, [team.id]: '' }))
                    }, 'Invite sent.')
                  }}
                >
                  <div className="min-w-56 flex-1">
                    <Field
                      label="Invite by Riot ID"
                      required
                      maxLength={50}
                      placeholder="Player#1234"
                      value={inviteTargets[team.id] ?? ''}
                      onChange={(e) => setInviteTargets((prev) => ({ ...prev, [team.id]: e.target.value }))}
                    />
                  </div>
                  <Button type="submit" size="sm" disabled={busy}>
                    Send invite
                  </Button>
                </form>
              )}

              {isCaptain && rosterOpen && team.memberCount < team.maxMembers && (
                <p className="mt-3 text-xs text-val-muted">
                  {team.inviteSlotsLeft} of {team.maxMembers - team.memberCount} invite slots left.
                  {' '}The player needs an account here already; a pending invite holds its seat until it is answered.
                </p>
              )}

              {isCaptain && rosterOpen && team.memberCount >= team.maxMembers && (
                <p className="mt-3 text-xs text-val-muted">
                  The roster is full ({team.maxMembers}/{team.maxMembers}).
                </p>
              )}
              {isCaptain && rosterOpen && team.memberCount < team.maxMembers && team.inviteSlotsLeft === 0 && (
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
                    {team.status === 'Withdrawn'
                      ? 'This team has withdrawn, so its roster is frozen.'
                      : team.status === 'WithdrawalRequested'
                        ? 'A withdrawal is waiting for the admin, so the roster is frozen until it is decided.'
                        : team.tournamentStatus === 'Finished'
                          ? 'This tournament is finished, so the roster is locked.'
                          : team.tournamentStatus === 'Running'
                            ? 'The tournament has started, so the roster is locked. No adding, removing or leaving.'
                            : 'Registration is closed, so the roster is locked. No adding, removing or leaving.'}
                  </p>
                )}
                {isCaptain && rosterOpen && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => {
                      if (window.confirm(`Remove ${team.name} completely? This cannot be undone.`))
                        run(() => deleteTeam(team.id), 'Team removed.')
                    }}
                  >
                    Remove team
                  </Button>
                )}
                {!isCaptain && rosterOpen && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => {
                      if (window.confirm(`Leave ${team.name}?`))
                        run(() => leaveTeam(team.id), 'You left the team.')
                    }}
                  >
                    Leave team
                  </Button>
                )}
                {isCaptain &&
                  team.status === 'Registered' &&
                  !rosterOpen &&
                  team.tournamentStatus !== 'Finished' && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => {
                      if (
                        window.confirm(
                          `Withdraw ${team.name} from the tournament? An admin has to approve it, and the roster freezes meanwhile.`,
                        )
                      )
                        run(
                          () => withdrawTeam(team.id),
                          'Withdrawal requested. The admin has to approve it.',
                        )
                    }}
                  >
                    Withdraw
                  </Button>
                )}
                <Button to={`/tournaments/${team.tournamentSlug || team.tournamentId}`} size="sm" variant="ghost">
                  Tournament
                </Button>
              </div>
            </Panel>
          </section>
        )
      })}
      </div>

      {(teams.length === 0 || joinableTournaments.length > 0) && (
        <section className="mt-10">
          <SectionTitle label="New team" title="Start a team" />
          <Panel className="mt-4 p-6">
            {joinableTournaments.length === 0 ? (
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
                    <span className="text-[12px] uppercase tracking-[0.22em] text-val-muted">
                      Tournament
                    </span>
                    <select
                      value={tournamentId}
                      onChange={(e) => setTournamentId(e.target.value)}
                      className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
                    >
                      <option value="">Pick one</option>
                      {joinableTournaments.map((t) => (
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

      {signedIn && canJoinWithCode && (
        <section className="mt-10">
          <SectionTitle label="Have a code" title="Join with a code" />
          <Panel className="mt-4 p-6">
            <p className="max-w-[560px] text-sm leading-relaxed text-val-muted">
              Your captain gives you an eight character code. Enter it here and you are on their team
              for that tournament, the same as accepting an invite.
            </p>
            <form className="mt-5 flex flex-wrap items-end gap-3" onSubmit={onJoin}>
              <div className="min-w-56 flex-1">
                <Field
                  label="Join code"
                  required
                  maxLength={20}
                  placeholder="ABCD2345"
                  autoComplete="off"
                  spellCheck={false}
                  value={joinCode}
                  onChange={(e) => setJoinCode(e.target.value.toUpperCase())}
                />
              </div>
              <Button type="submit" size="sm" disabled={busy}>
                Join
              </Button>
            </form>
          </Panel>
        </section>
      )}
    </div>
  )
}
