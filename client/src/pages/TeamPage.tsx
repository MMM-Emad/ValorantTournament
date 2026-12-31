import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { Alert } from '../components/AuthShell'
import { Button, EmptyState, Field, Panel, PanelSkeleton, SectionTitle, Skeleton, SkeletonRegion } from '../components/ui'
import {
  deleteTeam,
  invitePlayer,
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
import type { Team } from '../types'

export default function TeamPage() {
  const queryClient = useQueryClient()
  const user = useSession()
  const signedIn = Boolean(user)

  const [teams, setTeams] = useState<Team[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [tab, setTab] = useState<'current' | 'previous'>('current')

  const [inviteTargets, setInviteTargets] = useState<Record<number, string>>({})
  // Which team's name is being edited, and the draft for it. Keyed by team
  // id so several teams on the page never share one editing state.
  const [editingTeamId, setEditingTeamId] = useState<number | null>(null)
  const [nameDraft, setNameDraft] = useState('')

  // Registration lives on each tournament's page now; this page only
  // manages rosters, split into live tournaments and finished ones.
  const currentTeams = teams.filter((t) => t.tournamentStatus !== 'Finished')
  const previousTeams = teams.filter((t) => t.tournamentStatus === 'Finished')
  const shownTeams = tab === 'current' ? currentTeams : previousTeams

  const refresh = useCallback(async () => {
    // Signed out there is nothing to fetch: the page shows the sign in panel.
    if (!session.get()) {
      setLoading(false)
      return
    }
    try {
      setTeams(await listMyTeams())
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
    setTab('current')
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

  async function run(action: () => Promise<unknown>, done: string, tournamentId: number) {
    if (busy) return false
    setError('')
    setBusy(true)
    try {
      await action()
      toast.success(done)
      // Roster/name/withdrawal changes move more than this page: the
      // tournament page caches its team list, my-team state, bracket
      // (team names, withdrawal forfeits) and counts, and the home /
      // tournaments lists cache the team count. This page fetches
      // outside React Query, so mark those prefixes stale explicitly
      // or going back shows the pre-action copy within staleTime.
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['my-teams'] }),
        queryClient.invalidateQueries({ queryKey: ['tournament-teams', tournamentId] }),
        queryClient.invalidateQueries({ queryKey: ['bracket', tournamentId] }),
        queryClient.invalidateQueries({ queryKey: ['tournament'] }),
        queryClient.invalidateQueries({ queryKey: ['tournaments', 'all'] }),
      ])
      await refresh()
      return true
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'That did not work.')
      return false
    } finally {
      setBusy(false)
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
              Teams, rosters and join codes belong to an account. Sign in to see the team you are
              on, or create an account and register from a tournament's page.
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
      <div className="mt-8 flex gap-2 border-b border-line-soft">
        {(
          [
            ['current', `Current teams (${currentTeams.length})`],
            ['previous', `Previous teams (${previousTeams.length})`],
          ] as const
        ).map(([key, label]) => (
          <button
            key={key}
            onClick={() => setTab(key)}
            className={[
              'relative -mb-px px-4 py-3 text-sm font-semibold uppercase tracking-[0.08em] transition-colors',
              tab === key ? 'text-val-white' : 'text-val-muted hover:text-val-white',
            ].join(' ')}
          >
            {label}
            {tab === key && <span className="absolute inset-x-0 bottom-0 h-0.5 bg-val-red" />}
          </button>
        ))}
      </div>

      {shownTeams.length === 0 && (
        <div className="mt-10">
          {tab === 'current' ? (
            <EmptyState
              title="No current team"
              hint="Registration happens on the tournament's page: open a tournament with registration open and create a team or join with a code."
            />
          ) : (
            <EmptyState
              title="No previous teams"
              hint="Teams from finished tournaments will show up here."
            />
          )}
          {tab === 'current' && (
            <div className="mt-4">
              <Button to="/tournaments" size="sm">
                Browse tournaments
              </Button>
            </div>
          )}
        </div>
      )}

      <div id="my-teams" className="scroll-mt-24">
      {shownTeams.map((team) => {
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
                className="mt-2 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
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
                      team.tournamentId,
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
                <p className="text-xs uppercase tracking-[0.08em] text-val-muted">
                  {team.memberCount} / {team.maxMembers} players
                  {team.tournamentStatus !== 'Finished' && team.memberCount < team.minMembers && (
                    <span className="ml-2 text-val-muted/70">
                      {team.minMembers - team.memberCount} more to register
                    </span>
                  )}
                </p>
                <p className="text-xs uppercase tracking-[0.08em] text-val-muted">
                  {team.status === 'WithdrawalRequested' ? 'Withdrawal waiting for the admin' : team.status}
                </p>
              </div>

              <ul className="mt-4 space-y-2">
                {team.members.map((player) => (
                  <li key={player.userId} className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1 text-sm">
                    <span>
                      <span className={player.role === 'Captain' ? 'text-val-white' : 'text-val-white/70'}>
                        {player.userName}
                      </span>
                      <span className="ml-2 text-xs text-val-muted">{player.riotId}</span>
                    </span>
                    <span className="flex items-center gap-3">
                      <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                        {player.role}
                      </span>
                      {isCaptain &&
                        team.status !== 'Withdrawn' &&
                        team.tournamentStatus !== 'Finished' &&
                        player.userId !== user?.id && (
                        <button
                          className="text-xs uppercase tracking-[0.08em] text-val-muted hover:text-val-white hover:underline"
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
                                team.tournamentId,
                              )
                            }
                          }}
                        >
                          Make captain
                        </button>
                      )}
                      {isCaptain && rosterOpen && player.userId !== user?.id && (
                        <button
                          className="text-xs uppercase tracking-[0.08em] text-val-red hover:underline"
                          disabled={busy}
                          onClick={() => {
                            if (window.confirm(`Remove ${player.userName} from ${team.name}?`))
                              run(() => removeMember(team.id, player.userId), 'Player removed.', team.tournamentId)
                          }}
                        >
                          Remove
                        </button>
                      )}
                    </span>
                  </li>
                ))}
                {team.tournamentStatus !== 'Finished' &&
                  Array.from({ length: Math.max(0, empty) }).map((_, i) => (
                  <li key={`slot-${i}`} className="text-sm text-val-muted/50">
                    Empty slot
                  </li>
                ))}
              </ul>

              {isCaptain && rosterOpen && (
                <div className="mt-6 border-t border-line-soft pt-5">
                  <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                    Join code
                  </p>
                  <div className="mt-3 flex flex-wrap items-center gap-3">
                    <code className="border border-line bg-ink-2 px-4 py-2 text-base font-semibold tracking-[0.28em] tabular text-val-white">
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
                      onClick={() => run(() => rotateJoinCode(team.id), 'New join code generated.', team.tournamentId)}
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
                    }, 'Invite sent.', team.tournamentId)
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
                        run(() => deleteTeam(team.id), 'Team removed.', team.tournamentId)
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
                        run(() => leaveTeam(team.id), 'You left the team.', team.tournamentId)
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
                          team.tournamentId,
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

    </div>
  )
}
