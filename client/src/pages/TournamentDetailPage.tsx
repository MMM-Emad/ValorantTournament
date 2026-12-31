import { Suspense, lazy, useMemo, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { Button, Chip, EmptyState, Field, Panel, PanelSkeleton, SectionTitle, ShareIcon, Skeleton, SkeletonRegion, TrophyIcon, matchStatusLabel } from '../components/ui'
import {
  approveWithdrawal,
  createTeam,
  deleteTeam,
  disqualifyTeam,
  joinTeamByCode,
  rejectWithdrawal,
  renameTeam,
  transferCaptain,
} from '../api/teams'
// The bracket renderer is the heaviest component on the page and only
// the Bracket tab needs it: split it out so Overview loads without it.
const BracketView = lazy(() => import('../components/BracketView'))
import { RegistrationCountdown, TournamentStatusChip, formatDate, formatOf } from '../components/TournamentCard'
import { useNow } from '../lib/countdown'
import { shareTournament } from '../lib/share'
import { getTournamentBySlug, updateTournamentDiscord, updateTournamentRules } from '../api/tournaments'
import { listMyTeams, listTeams } from '../api/teams'
import { generateBracket, getBracket, publishBracket } from '../api/bracket'
import { isNotFound } from '../api/http'
import { errorMessage } from '../lib/api'
import { useSession } from '../lib/session'
import { toast } from '../lib/toast'
import { INVITES_CHANGED } from '../components/Layout'
import { useAdminScope } from '../lib/adminScope'
import type { Match, Team, Tournament } from '../types'

const tabs = ['Overview', 'Bracket', 'Matches', 'Teams'] as const

type Tab = (typeof tabs)[number]

// Stable fallback so the memoized team derivations below do not
// re-run on every render while the teams query is disabled/loading.
const NO_TEAMS: Team[] = []

const slugifyTab = (t: Tab) => t.toLowerCase()

export default function TournamentDetailPage() {
  const { slug } = useParams()
  const [params, setParams] = useSearchParams()
  const raw = params.get('tab')
  const tab: Tab = tabs.find((t) => slugifyTab(t) === raw) ?? 'Overview'
  const setTab = (t: Tab) =>
    setParams(t === 'Overview' ? {} : { tab: slugifyTab(t) }, { replace: true })

  const [onlyMine, setOnlyMine] = useState(false)
  const [teamSearch, setTeamSearch] = useState('')
  const [teamStatus, setTeamStatus] = useState('all')
  const [teamPage, setTeamPage] = useState(1)
  const [matchSearch, setMatchSearch] = useState('')
  const [matchStatus, setMatchStatus] = useState('all')
  const [matchPage, setMatchPage] = useState(1)
  // Navigating tournament -> tournament keeps this component mounted, so
  // the previous tournament's search/status/page would silently filter
  // this one's teams and matches. Reset the filters on slug change
  // (render-phase adjustment, same pattern as the admin pages).
  const [filtersSlug, setFiltersSlug] = useState(slug)
  if (filtersSlug !== slug) {
    setFiltersSlug(slug)
    setOnlyMine(false)
    setTeamSearch('')
    setTeamStatus('all')
    setTeamPage(1)
    setMatchSearch('')
    setMatchStatus('all')
    setMatchPage(1)
  }
  const [busy, setBusy] = useState(false)
  const [teamError, setTeamError] = useState('')
  // Which team's name the admin is editing, keyed by id so two cards never share it.
  const [renamingTeamId, setRenamingTeamId] = useState<number | null>(null)
  const [teamNameDraft, setTeamNameDraft] = useState('')
  const [rulesEditing, setRulesEditing] = useState(false)
  const [rulesDraft, setRulesDraft] = useState('')
  const [rulesError, setRulesError] = useState('')
  const [rulesBusy, setRulesBusy] = useState(false)
  const [discordEditing, setDiscordEditing] = useState(false)
  const [discordDraft, setDiscordDraft] = useState('')
  const [discordError, setDiscordError] = useState('')
  const [discordBusy, setDiscordBusy] = useState(false)
  const [registerOpen, setRegisterOpen] = useState(false)
  const [newTeamName, setNewTeamName] = useState('')
  const [joinCode, setJoinCode] = useState('')
  const [registerError, setRegisterError] = useState('')
  const [registerBusy, setRegisterBusy] = useState(false)
  // Hooks must run before the loading/not-found early returns below, in the
  // same order on every render (Rules of Hooks).
  const { canManage, isMainAdmin } = useAdminScope()
  const me = useSession()

  const meId = me?.id
  const queryClient = useQueryClient()

  // React Query owns every fetch on this page (the app-wide 30s staleTime
  // in main.tsx applies; mutations below invalidate explicitly, and the
  // cache is cleared on identity change there). Overview pays only for
  // the tournament plus, when signed in, the viewer's own teams — the
  // 300-team list and the full bracket load when a tab actually needs
  // them:
  // - my teams: the header's my-team/register state, BracketView's
  //   highlight and the Matches "My matches" filter. /api/team/mine
  //   includes withdrawn teams, matching what the old full-list scan
  //   found.
  // - bracket: the Bracket and Matches tabs (matches derive from it),
  //   plus a finished tournament whose champion the API did not name,
  //   where the banner falls back to the bracket's winner.
  // - teams: the Teams tab (search/pagination), plus the admin draw
  //   control on the Bracket tab, which counts registered teams and
  //   pending withdrawals — and only once the bracket is known to be
  //   undrawn, so a drawn tournament never pays for the list.
  // Keys carry the viewer id where the answer depends on who asks (an
  // admin sees the unpublished bracket and every team's details).
  const tournamentQuery = useQuery({
    queryKey: ['tournament', slug ?? '', meId ?? 'anon'],
    queryFn: () => getTournamentBySlug(slug ?? ''),
  })
  const tournament = tournamentQuery.data ?? null
  const tournamentId = tournament?.id
  const adminHere = tournamentId !== undefined && canManage(tournamentId)
  const myTeamsQuery = useQuery({
    queryKey: ['my-teams', meId],
    queryFn: listMyTeams,
    // A main admin cannot play in any tournament, so there is no
    // my-team state to load for them — skip the request entirely
    // instead of fetching a list the header then has to hide. A
    // tournament admin may still play elsewhere, so theirs loads.
    enabled: Boolean(meId) && !isMainAdmin,
  })
  const bracketNeeded =
    tab === 'Bracket' ||
    tab === 'Matches' ||
    (tournament?.status === 'Finished' && !tournament.championName)
  const bracketQuery = useQuery({
    queryKey: ['bracket', tournamentId, meId ?? 'anon'],
    queryFn: () => getBracket(tournamentId as number),
    enabled: tournamentId !== undefined && bracketNeeded,
  })
  const bracket = bracketQuery.data?.bracket ?? null
  const bracketNote = bracket ? '' : (bracketQuery.data?.message ?? '')
  const bracketPublished = Boolean(bracket?.bracketPublishedAt)
  const teamsNeeded =
    tab === 'Teams' ||
    (tab === 'Bracket' &&
      adminHere &&
      bracketQuery.isSuccess &&
      (!bracket || bracket.upperBracket.length === 0))
  const teamsQuery = useQuery({
    queryKey: ['tournament-teams', tournamentId, meId ?? 'anon'],
    queryFn: () => listTeams(tournamentId as number),
    enabled: tournamentId !== undefined && teamsNeeded,
  })
  const teams = teamsQuery.data ?? NO_TEAMS
  const teamsLoaded = teamsQuery.isSuccess

  // Each section fails on its own: one broken request must not dress
  // the rest up as empty ("No teams yet", "Not drawn yet").
  const sectionFailures = [
    ...(myTeamsQuery.isError ? ['your team'] : []),
    ...(teamsQuery.isError ? ['teams'] : []),
    ...(bracketQuery.isError ? ['bracket'] : []),
  ]
  const sectionError = sectionFailures.length
    ? `Could not load the ${sectionFailures.join(', ')}. What you see may be incomplete.`
    : ''
  // Only a 404 is "not found". A network or server failure says so,
  // instead of telling the visitor the tournament was removed.
  const loadError =
    tournamentQuery.isError && !isNotFound(tournamentQuery.error)
      ? errorMessage(tournamentQuery.error)
      : ''

  // Derived lists memoized: at 300 teams / 1,022 matches the grouping and
  // filtering must not redo O(N^2) array copies on every render (the page
  // re-renders on each countdown tick in its leaf controls' parent state).
  const myTeam = useMemo(
    () =>
      // !isMainAdmin also drops a copy cached before a promotion to
      // main admin: the disabled query above still returns it.
      me && !isMainAdmin && tournamentId !== undefined
        ? (myTeamsQuery.data?.find((t) => t.tournamentId === tournamentId) ?? null)
        : null,
    [myTeamsQuery.data, me, isMainAdmin, tournamentId],
  )
  const matches = useMemo<Match[]>(
    () =>
      bracket
        ? [
            ...bracket.upperBracket.flatMap((r) => r.matches),
            ...bracket.lowerBracket.flatMap((r) => r.matches),
            ...(bracket.grandFinal ? [bracket.grandFinal] : []),
          ].sort(
            (a, b) =>
              Number(a.isLowerBracket) - Number(b.isLowerBracket) ||
              a.roundNumber - b.roundNumber ||
              a.positionInRound - b.positionInRound,
          )
        : [],
    [bracket],
  )
  const shownMatches = useMemo(() => {
    const needle = matchSearch.trim().toLowerCase()
    return matches.filter((m) => {
      if (onlyMine && myTeam && m.teamAId !== myTeam.id && m.teamBId !== myTeam.id) return false
      if (matchStatus !== 'all' && m.status !== matchStatus) return false
      if (needle && !`${m.teamAName ?? ''} ${m.teamBName ?? ''} ${m.roundName}`.toLowerCase().includes(needle))
        return false
      return true
    })
  }, [matches, onlyMine, myTeam, matchStatus, matchSearch])
  const matchPageCount = Math.max(1, Math.ceil(shownMatches.length / 50))
  const safeMatchPage = Math.min(matchPage, matchPageCount)
  const matchesByRound = useMemo(() => {
    const groups: Record<string, Match[]> = {}
    for (const match of shownMatches.slice((safeMatchPage - 1) * 50, safeMatchPage * 50)) {
      const key = `${match.isLowerBracket ? 'Lower' : 'Upper'} / ${match.roundName}`
      ;(groups[key] ??= []).push(match)
    }
    return groups
  }, [shownMatches, safeMatchPage])
  const shownTeams = useMemo(() => {
    const needle = teamSearch.trim().toLowerCase()
    return teams.filter((t) => {
      if (teamStatus !== 'all' && t.status !== teamStatus) return false
      if (needle && !`${t.name} ${t.members.map((m) => m.userName).join(' ')}`.toLowerCase().includes(needle))
        return false
      return true
    })
  }, [teams, teamStatus, teamSearch])
  const teamPageCount = Math.max(1, Math.ceil(shownTeams.length / 24))
  const safeTeamPage = Math.min(teamPage, teamPageCount)
  const pagedTeams = shownTeams.slice((safeTeamPage - 1) * 24, safeTeamPage * 24)
  const drawCounts = useMemo(
    () => ({
      registered: teams.filter((t) => t.status === 'Registered').length,
      waiting: teams.some((t) => t.status === 'WithdrawalRequested'),
    }),
    [teams],
  )


  if (tournamentQuery.isLoading) {
    return (
      <div className="mx-auto max-w-6xl px-5 py-14">
        <SkeletonRegion label="Loading tournament">
          <Skeleton className="h-3 w-36" />
          <div className="mt-6 flex items-center gap-3">
            <Skeleton className="cut-tr h-6 w-20" />
            <Skeleton className="h-3 w-40" />
          </div>
          <Skeleton className="mt-4 h-14 w-2/3 md:h-16" />
          <div className="mt-8 flex flex-wrap gap-10 border-t border-line-soft pt-6">
            {Array.from({ length: 3 }, (_, i) => (
              <div key={i}>
                <Skeleton className="h-3 w-16" />
                <Skeleton className="mt-2 h-7 w-24" />
              </div>
            ))}
          </div>
          <div className="mt-10 flex gap-6 border-b border-line-soft pb-4">
            {Array.from({ length: 4 }, (_, i) => (
              <Skeleton key={i} className="h-4 w-20" />
            ))}
          </div>
          <PanelSkeleton lines={4} className="mt-8" />
        </SkeletonRegion>
      </div>
    )
  }

  if (!tournament) {
    return (
      <div className="mx-auto max-w-6xl px-5 py-20">
        <h1 className="text-4xl">{loadError ? 'Could not load the tournament' : 'Tournament not found'}</h1>
        <p className="mt-3 text-val-muted">
          {loadError || 'It may have been removed.'}{' '}
          <Link to="/tournaments" className="text-val-red underline-offset-4 hover:underline">
            Back to tournaments
          </Link>
        </p>
      </div>
    )
  }

  // Team mutations can move the team list, my-team state, bracket team
  // names / forfeits and the tournament's counts at once. Invalidate
  // all four; only the queries a tab has enabled refetch, the rest are
  // marked stale for when they are next opened.
  const invalidateAfterTeamChange = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['tournament', slug ?? ''] }),
      queryClient.invalidateQueries({ queryKey: ['tournament-teams', tournament.id] }),
      queryClient.invalidateQueries({ queryKey: ['my-teams'] }),
      queryClient.invalidateQueries({ queryKey: ['bracket', tournament.id] }),
      queryClient.invalidateQueries({ queryKey: ['tournaments', 'all'] }),
    ])

  const saveTeamName = async (teamId: number) => {
    const next = teamNameDraft.trim()
    if (!next) return
    setBusy(true)
    setTeamError('')
    try {
      await renameTeam(teamId, next)
      toast.success('Team name updated.')
      setRenamingTeamId(null)
      await invalidateAfterTeamChange()
    } catch (e) {
      setTeamError(e instanceof Error ? errorMessage(e) : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  // Draw/redraw/publish change the match ids and the tournament status:
  // refetch both so the Matches tab never links to deleted matches and
  // the header/rules lock follow the new state.
  const refreshAfterBracketChange = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['bracket', tournament.id] }),
      queryClient.invalidateQueries({ queryKey: ['tournament', slug ?? ''] }),
      queryClient.invalidateQueries({ queryKey: ['tournaments', 'all'] }),
    ])
  }
  // The draw/redraw response already carries the new bracket: seed the
  // cache with it so the tab updates instantly, then the invalidation
  // above refetches the authoritative copy behind it.
  const seedBracket = (fresh: Awaited<ReturnType<typeof generateBracket>>) => {
    if (fresh)
      queryClient.setQueryData(['bracket', tournament.id, meId ?? 'anon'], fresh)
  }

  const decideWithdrawal = async (teamId: number, approve: boolean) => {
    setBusy(true)
    setTeamError('')
    try {
      if (approve) await approveWithdrawal(teamId)
      else await rejectWithdrawal(teamId)
      toast.success(approve ? 'Withdrawal approved.' : 'Withdrawal rejected.')
      await invalidateAfterTeamChange()
    } catch (e) {
      setTeamError(e instanceof Error ? errorMessage(e) : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  const adminTeamAction = async (action: () => Promise<unknown>, done: string) => {
    setBusy(true)
    setTeamError('')
    try {
      await action()
      toast.success(done)
      await invalidateAfterTeamChange()
    } catch (e) {
      setTeamError(e instanceof Error ? errorMessage(e) : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  const signedIn = Boolean(me)
  // The bracket and withdrawal controls follow the API: a main admin, or an admin
  // of this tournament.
  const isAdmin = canManage(tournament.id)

  const myTeamIds = myTeam ? [myTeam.id] : []

  // Registration happens here, on the tournament's own page: create a team
  // in this tournament, or join one with its captain's code. My teams is
  // only for managing a roster you already have.
  const register = async (action: () => Promise<Team | null>, done: (team: Team | null) => string) => {
    if (registerBusy) return
    setRegisterBusy(true)
    setRegisterError('')
    try {
      const team = await action()
      toast.success(done(team))
      window.dispatchEvent(new Event(INVITES_CHANGED))
      setRegisterOpen(false)
      setNewTeamName('')
      setJoinCode('')
      await invalidateAfterTeamChange()
    } catch (e) {
      // Includes registration closing while the panel sat open: the
      // server's refusal shows inline, the panel stays put.
      setRegisterError(e instanceof Error ? errorMessage(e) : 'That did not work.')
    } finally {
      setRegisterBusy(false)
    }
  }

  const toneOf = (status: Match['status']): 'live' | 'soon' | 'done' | 'muted' =>
    status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'done' : 'muted'
  const hue = [352, 196, 268, 32][tournament.id % 4]

  // The API names the champion on Finished tournaments; the bracket/matches
  // fallbacks cover a response from before that field existed.
  const championName =
    tournament.status === 'Finished'
      ? (tournament.championName ??
        bracket?.grandFinal?.winnerName ??
        matches.find(
          (m) => m.nextMatchId === null && m.loserNextMatchId === null && m.winnerName,
        )?.winnerName ??
        null)
      : null

  return (
    <div>
      <section className="relative overflow-hidden border-b border-line-soft">
        {tournament.bannerUrl && (
          <>
            <img
              src={tournament.bannerUrl}
              alt=""
              className="absolute inset-0 h-full w-full object-cover"
            />
            <div className="absolute inset-0 bg-gradient-to-r from-ink-deep via-ink-deep/85 to-ink-deep/55" />
          </>
        )}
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
            className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
          >
            <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
            All tournaments
          </Link>

          <div className="mt-6 flex flex-wrap items-center gap-3">
            <DetailStatusChip tournament={tournament} />
            <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
              {formatOf(tournament)}
            </span>
          </div>

          <h1 className="mt-4 text-6xl md:text-7xl">{tournament.name}</h1>

          <div className="mt-8 flex flex-wrap items-end justify-between gap-6 border-t border-line-soft pt-6">
            <div className="flex flex-wrap gap-10">
              <div>
                <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Teams</p>
                <p className="font-display text-2xl tabular">{tournament.teamCount}</p>
              </div>
              <div>
                <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Registration</p>
                <RegistrationInfo tournament={tournament} />
              </div>
              <div>
                <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Format</p>
                <p className="font-display text-2xl">{formatOf(tournament)}</p>
              </div>
            </div>

            <div className="flex flex-wrap items-center gap-3">
              {signedIn && !isMainAdmin && myTeamsQuery.isPending ? (
                <Skeleton className="h-10 w-44" />
              ) : myTeam ? (
                <Button to="/team" variant="ghost" size="md">
                  You are in {myTeam.name} — My team
                </Button>
              ) : isAdmin ? (
                <span className="text-sm text-val-muted">
                  You run this tournament, so you cannot register as a player.
                </span>
              ) : (
                <RegisterTeamButton
                  tournament={tournament}
                  signedIn={signedIn}
                  onRegister={() => setRegisterOpen((open) => !open)}
                />
              )}
              {tournament.discordInviteUrl && (
                <Button variant="ghost" size="md" href={tournament.discordInviteUrl}>
                  Join the Discord
                </Button>
              )}
              <Button
                variant="ghost"
                size="md"
                onClick={() => void shareTournament(tournament.slug)}
              >
                <ShareIcon />
                Share
              </Button>
            </div>
          </div>

          {registerOpen && signedIn && !myTeam && !isAdmin && (
            <Panel className="mt-6 p-6">
              <div className="grid gap-8 md:grid-cols-2">
                <form
                  onSubmit={(e) => {
                    e.preventDefault()
                    if (!newTeamName.trim()) {
                      setRegisterError('Give your team a name first.')
                      return
                    }
                    void register(
                      () => createTeam(tournament.id, newTeamName.trim()),
                      (team) =>
                        `Team ${team?.name ?? newTeamName.trim()} created. Invite your players from My team.`,
                    )
                  }}
                >
                  <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                    Create a team
                  </p>
                  <div className="mt-3">
                    <Field
                      label="Team name"
                      required
                      maxLength={50}
                      value={newTeamName}
                      onChange={(e) => setNewTeamName(e.target.value)}
                      placeholder="Team name"
                    />
                  </div>
                  <Button type="submit" size="sm" className="mt-4" disabled={registerBusy}>
                    Create team
                  </Button>
                  <p className="mt-3 text-xs text-val-muted">
                    You are the captain. Invite players or share the join code from My team.
                  </p>
                </form>

                <form
                  onSubmit={(e) => {
                    e.preventDefault()
                    const code = joinCode.trim()
                    if (!code) {
                      setRegisterError('Enter the join code your captain gave you.')
                      return
                    }
                    void register(
                      () => joinTeamByCode(code),
                      (team) =>
                        team && team.tournamentId !== tournament.id
                          ? `You joined ${team.name} in ${team.tournamentName}.`
                          : `You joined ${team?.name ?? 'the team'}.`,
                    )
                  }}
                >
                  <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                    Join with a code
                  </p>
                  <div className="mt-3">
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
                  <Button type="submit" size="sm" variant="ghost" className="mt-4" disabled={registerBusy}>
                    Join team
                  </Button>
                  <p className="mt-3 text-xs text-val-muted">
                    Your captain gives you an eight character code for their team in this
                    tournament.
                  </p>
                </form>
              </div>
              {registerError && <p className="mt-4 text-sm text-val-red">{registerError}</p>}
            </Panel>
          )}
        </div>
      </section>

      <div className="mx-auto max-w-6xl px-5 py-10">
        {sectionError && (
          <div className="mb-6 flex items-start justify-between gap-4 border border-val-red/50 bg-val-red/10 px-4 py-3">
            <p className="text-sm text-val-red">{sectionError}</p>
            <button
              type="button"
              onClick={() => {
                void tournamentQuery.refetch()
                if (myTeamsQuery.isError) void myTeamsQuery.refetch()
                if (teamsQuery.isError) void teamsQuery.refetch()
                if (bracketQuery.isError) void bracketQuery.refetch()
              }}
              className="shrink-0 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
            >
              Retry
            </button>
          </div>
        )}
        {championName && (
          <div className="panel cut-tl-br relative mb-10 overflow-hidden border border-val-red/50 px-6 py-6 shadow-[0_18px_44px_rgba(255,70,85,0.18)]">
            <div
              className="absolute inset-0"
              style={{
                background:
                  'radial-gradient(80% 160% at 8% 50%, rgba(255,70,85,0.28), transparent 60%)',
              }}
            />
            <div className="absolute inset-0 grid-lines opacity-40" />
            <div className="relative flex flex-wrap items-center gap-5">
              <span className="cut-btn flex h-14 w-14 items-center justify-center border border-val-red/60 bg-val-red/10 text-val-red shadow-[0_0_28px_rgba(255,70,85,0.35)]">
                <TrophyIcon className="h-7 w-7" />
              </span>
              <div className="min-w-0">
                <p className="label">Champions</p>
                <p className="mt-1 truncate font-display text-4xl leading-none md:text-5xl">
                  {championName}
                </p>
              </div>
            </div>
          </div>
        )}

        <div className="flex gap-2 overflow-x-auto border-b border-line-soft">
          {tabs.map((t) => (
            <button
              key={t}
              onClick={() => setTab(t)}
              className={[
                'relative -mb-px px-4 py-3 text-sm font-semibold uppercase tracking-[0.08em] transition-colors',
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
                <SectionTitle label="Rules" title="This tournament" />
                <Panel className="mt-4 p-6">
                  {rulesEditing ? (
                    <div className="space-y-3">
                      <textarea
                        value={rulesDraft}
                        onChange={(e) => setRulesDraft(e.target.value)}
                        rows={10}
                        maxLength={10000}
                        placeholder={'One rule per line. Plain text only.'}
                        className="w-full border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
                      />
                      {rulesError && <p className="text-sm text-val-red">{rulesError}</p>}
                      <div className="flex flex-wrap gap-2">
                        <Button
                          size="sm"
                          disabled={rulesBusy}
                          onClick={async () => {
                            setRulesBusy(true)
                            setRulesError('')
                            try {
                              const saved = await updateTournamentRules(tournament.id, rulesDraft)
                              if (saved) queryClient.setQueryData(['tournament', slug ?? '', meId ?? 'anon'], saved)
                              setRulesEditing(false)
                              toast.success('Rules saved.')
                            } catch (e) {
                              setRulesError(e instanceof Error ? errorMessage(e) : 'Could not save the rules.')
                            } finally {
                              setRulesBusy(false)
                            }
                          }}
                        >
                          Save rules
                        </Button>
                        <Button size="sm" variant="ghost" disabled={rulesBusy} onClick={() => setRulesEditing(false)}>
                          Cancel
                        </Button>
                      </div>
                      <p className="text-xs text-val-muted">
                        Rules lock once registration closes, so write them before then.
                      </p>
                    </div>
                  ) : (
                    <div className="space-y-4">
                      {tournament.rules ? (
                        // Plain text with its line breaks kept; never HTML, so an
                        // admin's text cannot inject markup into the page.
                        <p className="whitespace-pre-line text-sm leading-6 text-val-muted">{tournament.rules}</p>
                      ) : (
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
                      )}
                      {isAdmin && (
                        <RulesEditControl
                          tournament={tournament}
                          onEdit={() => {
                            setRulesDraft(tournament.rules ?? '')
                            setRulesError('')
                            setRulesEditing(true)
                          }}
                        />
                      )}
                    </div>
                  )}
                </Panel>

                {(isAdmin || tournament.discordInviteUrl) && (
                  <>
                    <div className="mt-6">
                      <SectionTitle label="Discord" title="Tournament server" />
                    </div>
                    <Panel className="mt-4 p-6">
                      {discordEditing ? (
                        <div className="space-y-3">
                          <input
                            value={discordDraft}
                            onChange={(e) => setDiscordDraft(e.target.value)}
                            maxLength={200}
                            placeholder="discord.gg/your-server"
                            className="w-full border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
                          />
                          {discordError && <p className="text-sm text-val-red">{discordError}</p>}
                          <div className="flex flex-wrap gap-2">
                            <Button
                              size="sm"
                              disabled={discordBusy}
                              onClick={async () => {
                                setDiscordBusy(true)
                                setDiscordError('')
                                try {
                                  const saved = await updateTournamentDiscord(
                                    tournament.id,
                                    discordDraft.trim(),
                                  )
                                  if (saved) queryClient.setQueryData(['tournament', slug ?? '', meId ?? 'anon'], saved)
                                  setDiscordEditing(false)
                                  toast.success('Discord invite saved.')
                                } catch (e) {
                                  setDiscordError(
                                    e instanceof Error
                                      ? errorMessage(e)
                                      : 'Could not save the Discord invite.',
                                  )
                                } finally {
                                  setDiscordBusy(false)
                                }
                              }}
                            >
                              Save invite
                            </Button>
                            <Button
                              size="sm"
                              variant="ghost"
                              disabled={discordBusy}
                              onClick={() => setDiscordEditing(false)}
                            >
                              Cancel
                            </Button>
                          </div>
                          <p className="text-xs text-val-muted">
                            A discord.gg or discord.com/invite link. It stays editable at any
                            time, and leaving it empty removes the join button.
                          </p>
                        </div>
                      ) : (
                        <div className="space-y-4">
                          {tournament.discordInviteUrl ? (
                            <p className="text-sm leading-6 text-val-muted">
                              Players meet in the tournament Discord server.{' '}
                              <a
                                href={tournament.discordInviteUrl}
                                target="_blank"
                                rel="noreferrer"
                                className="text-val-red underline-offset-4 hover:underline"
                              >
                                Join the Discord
                              </a>
                            </p>
                          ) : (
                            <p className="text-sm leading-6 text-val-muted">
                              No Discord server linked yet. Add the invite and every visitor
                              gets a join button in the header.
                            </p>
                          )}
                          {isAdmin && (
                            <Button
                              size="sm"
                              variant="ghost"
                              onClick={() => {
                                setDiscordDraft(tournament.discordInviteUrl ?? '')
                                setDiscordError('')
                                setDiscordEditing(true)
                              }}
                            >
                              {tournament.discordInviteUrl ? 'Edit Discord invite' : 'Add Discord invite'}
                            </Button>
                          )}
                        </div>
                      )}
                    </Panel>
                  </>
                )}
              </div>
            </div>
          )}

          {tab === 'Bracket' && (
            bracketQuery.isLoading ? (
              <SkeletonRegion label="Loading bracket">
                <PanelSkeleton lines={6} />
              </SkeletonRegion>
            ) : (
            <div className="space-y-10">
              {!bracket || bracket.upperBracket.length === 0 ? (
                <div className="space-y-4">
                  {/* Per-query, not the aggregated sectionError: a failed
                      bracket load is not "not drawn yet", and a failed
                      my-teams load must not hide the draw control. */}
                  {bracketQuery.isError ? (
                    <EmptyState
                      title="Could not load the bracket"
                      hint="Use Retry above; this is a load failure, not an undrawn bracket."
                    />
                  ) : (
                    <EmptyState
                      title={bracketNote ? 'Not published yet' : 'Not drawn yet'}
                      hint={bracketNote || 'The bracket is drawn at random once registration closes.'}
                    />
                  )}
                  {isAdmin &&
                    !bracketQuery.isError &&
                    !teamsQuery.isError &&
                    teamsQuery.isLoading && <PanelSkeleton lines={1} />}
                  {isAdmin && !bracketQuery.isError && !teamsQuery.isError && teamsLoaded && (
                    <DrawBracketControl
                      tournament={tournament}
                      registered={drawCounts.registered}
                      waiting={drawCounts.waiting}
                      busy={busy}
                      onDraw={async () => {
                        setBusy(true)
                        try {
                          const fresh = await generateBracket(tournament.id, false)
                          seedBracket(fresh)
                          await refreshAfterBracketChange()
                          toast.success('Bracket drawn.')
                        } catch (e) {
                          toast.error(e instanceof Error ? errorMessage(e) : 'Could not draw the bracket.')
                        } finally {
                          setBusy(false)
                        }
                      }}
                    />
                  )}
                </div>
              ) : (
                <>
                  {isAdmin && !bracketPublished && (
                    <div className="flex flex-wrap items-center gap-3">
                      <Button
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Redraw the whole bracket? This only works while no match has been played.')) return
                          setBusy(true)
                          try {
                            const fresh = await generateBracket(tournament.id, true)
                            seedBracket(fresh)
                            await refreshAfterBracketChange()
                            toast.success('Bracket redrawn.')
                          } catch (e) {
                            toast.error(e instanceof Error ? errorMessage(e) : 'Could not redraw the bracket.')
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

                  {isAdmin && !bracketPublished && (
                    <div className="flex flex-wrap items-center gap-3 border border-val-red/40 bg-val-red/5 px-4 py-3">
                      <Button
                        size="sm"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Publish the bracket? Players will see it, and it can no longer be redrawn.')) return
                          setBusy(true)
                          try {
                            await publishBracket(tournament.id)
                            await refreshAfterBracketChange()
                            toast.success('Bracket published.')
                          } catch (e) {
                            toast.error(e instanceof Error ? errorMessage(e) : 'Could not publish the bracket.')
                          } finally {
                            setBusy(false)
                          }
                        }}
                      >
                        Publish bracket
                      </Button>
                      <span className="text-xs text-val-muted">
                        Players cannot see the bracket or the matches until you publish, and redrawing stops after that.
                      </span>
                    </div>
                  )}

                  <Suspense
                    fallback={
                      <SkeletonRegion label="Loading bracket">
                        <PanelSkeleton lines={6} />
                      </SkeletonRegion>
                    }
                  >
                    {/* Keyed by tournament: navigating tournament ->
                        tournament kept the old bracket's search, side,
                        page and open round-time edit forms mounted. */}
                    <BracketView
                      key={tournament.id}
                      bracket={bracket}
                      myTeamId={myTeam?.id ?? null}
                      onSaved={async () => {
                        await queryClient.invalidateQueries({
                          queryKey: ['bracket', tournament.id],
                        })
                      }}
                    />
                  </Suspense>
                </>
              )}

            </div>
            )
          )}

          {tab === 'Matches' && (
            matches.length === 0 ? (
              bracketQuery.isLoading ? (
                <SkeletonRegion label="Loading matches">
                  <PanelSkeleton lines={6} />
                </SkeletonRegion>
              ) : bracketQuery.isError ? (
                <EmptyState
                  title="Could not load the matches"
                  hint="Use Retry above; this is a load failure, not an undrawn bracket."
                />
              ) : (
                <EmptyState title="No matches yet" hint={bracketNote || 'They show up here once the bracket is drawn.'} />
              )
            ) : (
              <div>
                <div className="mb-6 flex flex-wrap gap-3">
                  <input
                    value={matchSearch}
                    onChange={(e) => { setMatchSearch(e.target.value); setMatchPage(1) }}
                    placeholder="Search team or round"
                    className="min-w-56 flex-1 border border-line bg-ink px-4 py-2.5 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
                  />
                  <select
                    value={matchStatus}
                    onChange={(e) => { setMatchStatus(e.target.value); setMatchPage(1) }}
                    className="border border-line bg-ink px-4 py-2.5 text-sm outline-none focus:border-val-red"
                    aria-label="Match status"
                  >
                    <option value="all">All statuses</option>
                    <option value="Scheduled">Scheduled</option>
                    <option value="AwaitingResult">Awaiting result</option>
                    <option value="Done">Done</option>
                    <option value="Forfeit">Forfeit</option>
                    <option value="Bye">Bye</option>
                  </select>
                </div>
                {signedIn && myTeamIds.length > 0 && (
                  <div className="mb-6 flex flex-wrap items-center gap-3">
                    <button
                      onClick={() => { setOnlyMine(false); setMatchPage(1) }}
                      className={`px-3 py-1.5 text-xs uppercase tracking-[0.08em] ${onlyMine ? 'text-val-muted hover:text-val-white' : 'bg-val-red text-ink-deep'}`}
                    >
                      All matches
                    </button>
                    <button
                      onClick={() => { setOnlyMine(true); setMatchPage(1) }}
                      className={`px-3 py-1.5 text-xs uppercase tracking-[0.08em] ${onlyMine ? 'bg-val-red text-ink-deep' : 'text-val-muted hover:text-val-white'}`}
                    >
                      My matches
                    </button>
                  </div>
                )}

                {shownMatches.length === 0 && (
                  // Only an unfiltered "My matches" view means the team
                  // has no matches; a search/status filter hiding them
                  // all is a different empty state.
                  onlyMine && myTeam && matchSearch.trim() === '' && matchStatus === 'all' ? (
                    <EmptyState title="Nothing for your team yet" hint="Your matches appear here once they are drawn." />
                  ) : (
                    <EmptyState title="No matches match" hint="Try a different search or status." />
                  )
                )}

                <div className="space-y-8">
                  {Object.entries(matchesByRound).map(([round, list]) => (
                    <section key={round}>
                      <SectionTitle label={round.split(' / ')[0]} title={round.split(' / ')[1]} />
                      <div className="mt-3 space-y-2">
                        {list.map((match) => (
                          <Link key={match.id} to={`/matches/${match.id}`} className="block">
                            <Panel flat className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 transition-colors hover:border-val-red/60">
                              <div className="flex min-w-0 items-center gap-3">
                                <span className="text-sm tabular text-val-muted">
                                  M{match.positionInRound}
                                </span>
                                <span className="truncate text-sm">
                                  <span className={match.winnerTeamId === match.teamAId && match.winnerTeamId !== null ? 'text-val-white' : 'text-val-white/75'}>
                                    {match.teamAName ?? 'TBD'}
                                  </span>
                                  <span className="mx-2 text-val-muted">
                                    {match.status === 'Done' || match.status === 'Forfeit'
                                      ? `${match.teamAScore} - ${match.teamBScore}`
                                      : match.teamAMapWins + match.teamBMapWins > 0
                                        ? `${match.teamAMapWins} - ${match.teamBMapWins}`
                                        : 'vs'}
                                  </span>
                                  <span className={match.winnerTeamId === match.teamBId && match.winnerTeamId !== null ? 'text-val-white' : 'text-val-white/75'}>
                                    {match.teamBName ?? 'TBD'}
                                  </span>
                                </span>
                              </div>

                              <div className="flex items-center gap-3">
                                <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                                  BO{match.bestOf}
                                  {match.scheduledAt ? ` - ${formatDate(match.scheduledAt)}` : ''}
                                </span>
                                <Chip tone={toneOf(match.status)}>{matchStatusLabel(match.status)}</Chip>
                              </div>
                            </Panel>
                          </Link>
                        ))}
                      </div>
                    </section>
                  ))}
                </div>
                {shownMatches.length > 50 && (
                  <div className="mt-8 flex flex-wrap items-center justify-between gap-3">
                    <p className="text-sm text-val-muted">
                      Page {safeMatchPage} of {matchPageCount} — {shownMatches.length} matches
                    </p>
                    <div className="flex gap-2">
                      <Button size="sm" variant="ghost" disabled={safeMatchPage <= 1} onClick={() => setMatchPage(safeMatchPage - 1)}>
                        Previous
                      </Button>
                      <Button size="sm" variant="ghost" disabled={safeMatchPage >= matchPageCount} onClick={() => setMatchPage(safeMatchPage + 1)}>
                        Next
                      </Button>
                    </div>
                  </div>
                )}
              </div>
            )
          )}

          {tab === 'Teams' && (
            <>
              {teamError && (
                <div className="mb-4 flex items-start justify-between gap-4 border border-val-red/50 bg-val-red/10 px-4 py-3">
                  <p className="text-sm text-val-red">{teamError}</p>
                  <button
                    type="button"
                    onClick={() => setTeamError('')}
                    className="shrink-0 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
                  >
                    Dismiss
                  </button>
                </div>
              )}
              {teamsQuery.isLoading ? (
                <PanelSkeleton lines={4} />
              ) : teams.length === 0 ? (
              teamsQuery.isError ? (
                <EmptyState title="Could not load the teams" hint="Use Retry above; this is a load failure, not an empty list." />
              ) : (
                <EmptyState title="No teams yet" hint="The first team to register shows up here." />
              )
            ) : (
              <>
              <div className="mb-6 flex flex-wrap gap-3">
                <input
                  value={teamSearch}
                  onChange={(e) => { setTeamSearch(e.target.value); setTeamPage(1) }}
                  placeholder="Search team or player"
                  className="min-w-56 flex-1 border border-line bg-ink px-4 py-2.5 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
                />
                <select
                  value={teamStatus}
                  onChange={(e) => { setTeamStatus(e.target.value); setTeamPage(1) }}
                  className="border border-line bg-ink px-4 py-2.5 text-sm outline-none focus:border-val-red"
                  aria-label="Team status"
                >
                  <option value="all">All statuses</option>
                  <option value="Registered">Registered</option>
                  <option value="Incomplete">Incomplete</option>
                  <option value="WithdrawalRequested">Withdrawal waiting</option>
                  <option value="Withdrawn">Withdrawn</option>
                </select>
              </div>
              {shownTeams.length === 0 ? (
                <EmptyState title="No teams match" hint="Try a different search or status." />
              ) : (
              <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
                {pagedTeams.map((team) => (
                  <Panel flat key={team.id} className="p-5">
                    <div className="flex items-start justify-between">
                      <div>
                        <p className="text-xl font-semibold">{team.name}</p>
                      </div>
                      <span className="font-display text-2xl text-val-muted tabular">
                        {team.memberCount}/{team.maxMembers}
                      </span>
                    </div>

                    {/* Admins see every team's status, Registered included,
                        so a glance at the grid says who is actually in.
                        Everyone else only gets the warnings. */}
                    {(isAdmin || team.status !== 'Registered') && (
                      <p
                        className={`mt-2 text-xs uppercase tracking-[0.08em] ${
                          team.status === 'Registered' ? 'text-val-muted' : 'text-val-red'
                        }`}
                      >
                        {team.status === 'Registered'
                          ? 'Registered'
                          : team.status === 'WithdrawalRequested'
                            ? 'Withdrawal waiting'
                            : team.status === 'Incomplete'
                              ? `Incomplete — needs ${Math.max(0, team.minMembers - team.memberCount)} more`
                              : 'Withdrawn'}
                      </p>
                    )}

                    {isAdmin && team.status === 'WithdrawalRequested' && (
                      <div className="mt-3 flex gap-2">
                        <Button
                          size="sm"
                          disabled={busy}
                          onClick={() => {
                            if (
                              window.confirm(
                                `Approve ${team.name}'s withdrawal? This cannot be undone; its open matches become forfeits.`,
                              )
                            )
                              void decideWithdrawal(team.id, true)
                          }}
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
                    {isAdmin && tournament.status !== 'Finished' && team.status !== 'Withdrawn' && (
                      <div className="mt-3 border-t border-line-soft pt-3">
                        {renamingTeamId === team.id ? (
                          <form
                            className="flex flex-wrap items-end gap-2"
                            onSubmit={(event) => {
                              event.preventDefault()
                              void saveTeamName(team.id)
                            }}
                          >
                            <div className="min-w-40 flex-1">
                              <Field
                                label="Team name"
                                required
                                maxLength={50}
                                value={teamNameDraft}
                                onChange={(e) => setTeamNameDraft(e.target.value)}
                              />
                            </div>
                            <Button
                              type="submit"
                              size="sm"
                              disabled={busy || !teamNameDraft.trim() || teamNameDraft.trim() === team.name}
                            >
                              Save
                            </Button>
                            <Button
                              type="button"
                              size="sm"
                              variant="ghost"
                              disabled={busy}
                              onClick={() => setRenamingTeamId(null)}
                            >
                              Cancel
                            </Button>
                          </form>
                        ) : (
                          <button
                            type="button"
                            className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted hover:text-val-white"
                            onClick={() => {
                              setTeamNameDraft(team.name)
                              setRenamingTeamId(team.id)
                            }}
                          >
                            Rename team
                          </button>
                        )}
                      </div>
                    )}
                    {isAdmin && tournament.status !== 'Finished' && (
                      <div className="mt-3 flex flex-wrap gap-2">
                        {team.status !== 'Withdrawn' && team.status !== 'Incomplete' && (
                          <Button
                            size="sm"
                            variant="ghost"
                            disabled={busy}
                            onClick={() => {
                              if (
                                window.confirm(
                                  `Disqualify ${team.name}? The team is out and its open matches become forfeits.`,
                                )
                              ) {
                                void adminTeamAction(
                                  () => disqualifyTeam(team.id),
                                  'Team disqualified.',
                                )
                              }
                            }}
                          >
                            Disqualify
                          </Button>
                        )}
                        {!tournament.bracketGeneratedAt &&
                          team.status !== 'WithdrawalRequested' && (
                          <Button
                            size="sm"
                            variant="ghost"
                            disabled={busy}
                            onClick={() => {
                              if (
                                window.confirm(
                                  `Delete ${team.name} completely? Only possible before the bracket is drawn.`,
                                )
                              ) {
                                void adminTeamAction(() => deleteTeam(team.id), 'Team deleted.')
                              }
                            }}
                          >
                            Delete team
                          </Button>
                        )}
                      </div>
                    )}
                    <ul className="mt-4 space-y-1.5 border-t border-line-soft pt-3 text-xs text-val-white/55">
                      {team.members.map((player) => (
                        <li key={player.userId} className="flex items-center justify-between">
                          <span className={player.role === 'Captain' ? 'text-val-white' : ''}>
                            {player.userName}
                          </span>
                          {player.role === 'Captain' ? (
                            <span className="text-xs uppercase tracking-[0.08em] text-val-red">
                              Captain
                            </span>
                          ) : (
                            isAdmin &&
                            tournament.status !== 'Finished' &&
                            team.status !== 'Withdrawn' && (
                              <button
                                type="button"
                                className="text-xs uppercase tracking-[0.08em] text-val-muted hover:text-val-white"
                                disabled={busy}
                                onClick={() => {
                                  if (window.confirm(`Make ${player.userName} captain of ${team.name}?`)) {
                                    void adminTeamAction(
                                      () => transferCaptain(team.id, player.userId),
                                      'Captaincy handed over.',
                                    )
                                  }
                                }}
                              >
                                Make captain
                              </button>
                            )
                          )}
                        </li>
                      ))}
                    </ul>
                  </Panel>
                ))}
              </div>
              )}
              {shownTeams.length > 24 && (
                <div className="mt-8 flex flex-wrap items-center justify-between gap-3">
                  <p className="text-sm text-val-muted">
                    Page {safeTeamPage} of {teamPageCount} — {shownTeams.length} teams
                  </p>
                  <div className="flex gap-2">
                    <Button size="sm" variant="ghost" disabled={safeTeamPage <= 1} onClick={() => setTeamPage(safeTeamPage - 1)}>
                      Previous
                    </Button>
                    <Button size="sm" variant="ghost" disabled={safeTeamPage >= teamPageCount} onClick={() => setTeamPage(safeTeamPage + 1)}>
                      Next
                    </Button>
                  </div>
                </div>
              )}
              </>
            )}
            </>
          )}
        </div>
      </div>
    </div>
  )
}



// The shared card badge, so detail, card and home featured can never
// disagree on Open / Upcoming / Closed.
function DetailStatusChip({ tournament }: { tournament: Tournament }) {
  return <TournamentStatusChip tournament={tournament} />
}

// Leaf on the shared tick: registrationOpen is computed by the server at
// fetch time, so without this the Draw button stayed disabled after the
// countdown hit zero until a manual refresh.
function DrawBracketControl({
  tournament,
  registered,
  waiting,
  busy,
  onDraw,
}: {
  tournament: Tournament
  // Counted once by the parent (useMemo), not refiltered from 300 teams
  // on every one-second countdown tick here.
  registered: number
  waiting: boolean
  busy: boolean
  onDraw: () => Promise<void>
}) {
  const now = useNow()
  const registrationStillOpen =
    tournament.status === 'Registration' &&
    !tournament.bracketGeneratedAt &&
    new Date(tournament.registrationOpenAt).getTime() <= now &&
    now < new Date(tournament.registrationCloseAt).getTime()
  const reason =
    tournament.status === 'Finished'
      ? 'This tournament is finished.'
      : registrationStillOpen
        ? 'Registration is still open.'
        : registered < 2
          ? `Only ${registered} registered team${registered === 1 ? '' : 's'}; at least two are needed.`
          : waiting
            ? 'A withdrawal is waiting for a decision.'
            : ''
  return (
    <div className="flex flex-wrap items-center gap-3">
      <Button disabled={busy || Boolean(reason)} onClick={() => void onDraw()}>
        Draw the bracket
      </Button>
      {reason && <span className="text-xs text-val-muted">{reason}</span>}
    </div>
  )
}

// Leaf on the shared 1s tick: while registration is ahead or open, the
// dates and countdown; the moment it closes, just "Closed" — the old
// deadline is noise once nobody can register.
function RegistrationInfo({ tournament }: { tournament: Tournament }) {
  const now = useNow()
  const closed =
    tournament.status === 'Running' ||
    tournament.status === 'Finished' ||
    !!tournament.bracketGeneratedAt ||
    now >= new Date(tournament.registrationCloseAt).getTime()
  if (closed) {
    return <p className="font-display text-2xl uppercase">Closed</p>
  }
  return (
    <>
      <p className="font-display text-2xl tabular">
        {formatDate(tournament.registrationOpenAt)} - {formatDate(tournament.registrationCloseAt)}
      </p>
      <RegistrationCountdown
        tournament={tournament}
        className="mt-1.5 block text-xs uppercase tracking-[0.08em] text-val-red"
      />
    </>
  )
}

// Leaf on the shared 1s tick, mirroring the server's rules lock: editable in
// Draft, or in Registration until the close time passes or the bracket is
// drawn. The button turns into the lock note the moment registration closes.
function RulesEditControl({
  tournament,
  onEdit,
}: {
  tournament: Tournament
  onEdit: () => void
}) {
  const now = useNow()
  const editable =
    tournament.status === 'Draft' ||
    (tournament.status === 'Registration' &&
      !tournament.bracketGeneratedAt &&
      now < new Date(tournament.registrationCloseAt).getTime())
  if (!editable) {
    return (
      <p className="text-xs text-val-muted">
        Rules are locked: editing closed when registration closed.
      </p>
    )
  }
  return (
    <Button size="sm" variant="ghost" onClick={onEdit}>
      {tournament.rules ? 'Edit rules' : 'Add rules'}
    </Button>
  )
}

// Leaf on the shared 1s tick: the button appears/disappears the moment
// registration opens or closes, without re-rendering the whole page.
// Mirrors the server's IsRegistrationOpen (status, window, not drawn).
function RegisterTeamButton({
  tournament,
  signedIn,
  onRegister,
}: {
  tournament: Tournament
  signedIn: boolean
  onRegister: () => void
}) {
  const now = useNow()
  const open =
    tournament.status === 'Registration' &&
    !tournament.bracketGeneratedAt &&
    new Date(tournament.registrationOpenAt).getTime() <= now &&
    now < new Date(tournament.registrationCloseAt).getTime()
  if (!open) return null
  if (!signedIn) {
    return (
      <Button
        to={`/login?from=${encodeURIComponent(`/tournaments/${tournament.slug}`)}`}
        size="md"
      >
        Register team
      </Button>
    )
  }
  return (
    <Button size="md" onClick={onRegister}>
      Register team
    </Button>
  )
}
