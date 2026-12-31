import { useEffect, useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { listPlayers } from '../../api/players'
import { Button, Chip, EmptyState, Panel, PanelSkeleton, SkeletonRegion } from '../../components/ui'
import { errorMessage } from '../../lib/api'

const PAGE_SIZE = 50

// The players directory. The API scopes it: a main admin sees every account,
// a tournament admin only the players of the tournaments they run, contact
// details included so they never have to go through a main admin to reach
// their own registrants. Search, the tournament filter and paging are
// server-side: at 300 teams the directory is 2,100+ players, and shipping
// all of them to filter in the browser froze the page on every keystroke.
export default function PlayersPage() {
  const [search, setSearch] = useState('')
  const [debouncedSearch, setDebouncedSearch] = useState('')
  const [tournamentId, setTournamentId] = useState<number | 'all'>('all')
  const [page, setPage] = useState(1)

  useEffect(() => {
    // Page reset rides with the debounced search, not the keystroke:
    // resetting on change fetched page 1 of the old search first, then
    // page 1 of the new one when the debounce landed. Only when the
    // debounced value actually changes — the mount run (and typing
    // back to the same search) must not yank a pager back to page 1.
    if (search.trim() === debouncedSearch) return
    const timer = setTimeout(() => {
      setDebouncedSearch(search.trim())
      setPage(1)
    }, 300)
    return () => clearTimeout(timer)
  }, [search, debouncedSearch])

  const { data, isLoading, isError, error, refetch } = useQuery({
    queryKey: ['players', debouncedSearch, tournamentId, page],
    queryFn: () =>
      listPlayers({
        search: debouncedSearch || undefined,
        tournamentId: tournamentId === 'all' ? undefined : tournamentId,
        page,
        pageSize: PAGE_SIZE,
      }),
    placeholderData: keepPreviousData,
  })

  const players = data?.players ?? []
  const tournaments = data?.tournaments ?? []
  const totalCount = data?.totalCount ?? 0
  const pageCount = Math.max(1, Math.ceil(totalCount / PAGE_SIZE))
  const shown = players

  return (
    <div className="mx-auto max-w-6xl px-5 py-12">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Admin</p>
      </div>

      <div className="mt-5 flex flex-wrap items-end justify-between gap-6">
        <div>
          <h1 className="text-5xl">Players</h1>
          <p className="mt-2 text-sm text-val-muted">
            {data?.isMainAdmin
              ? 'Every registered account.'
              : 'The players registered in the tournaments you run.'}
          </p>
        </div>
        {data && (
          <div className="cut-tl-br border border-line bg-surface/50 px-5 py-3">
            <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Players</p>
            <p className="mt-1 font-display text-2xl tabular">{totalCount}</p>
          </div>
        )}
      </div>


      <div className="mt-8 flex flex-wrap gap-3">
        <input
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          placeholder="Search name, email, Riot ID or Discord"
          className="min-w-64 flex-1 border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
        />
        {tournaments.length > 1 && (
          <select
            value={tournamentId}
            onChange={(e) => {
              setTournamentId(e.target.value === 'all' ? 'all' : Number(e.target.value))
              setPage(1)
            }}
            className="border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
            aria-label="Tournament"
          >
            <option value="all">All tournaments</option>
            {tournaments.map((t) => (
              <option key={t.id} value={t.id}>
                {t.name}
              </option>
            ))}
          </select>
        )}
      </div>

      {isLoading && (
        <SkeletonRegion label="Loading players" className="mt-8 space-y-4">
          <PanelSkeleton lines={3} className="p-5" />
          <PanelSkeleton lines={3} className="p-5" />
          <PanelSkeleton lines={3} className="p-5" />
        </SkeletonRegion>
      )}

      {isError && (
        <div className="mt-8 flex items-start justify-between gap-4 border border-val-red/50 bg-val-red/10 px-4 py-3">
          <p className="text-sm text-val-red">{errorMessage(error)}</p>
          <button
            type="button"
            onClick={() => void refetch()}
            className="shrink-0 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
          >
            Retry
          </button>
        </div>
      )}

      {data && shown.length === 0 && (
        <div className="mt-8">
          <EmptyState
            title={totalCount === 0 && !debouncedSearch && tournamentId === 'all' ? 'No players yet' : 'Nobody matches'}
            hint={
              totalCount === 0 && !debouncedSearch && tournamentId === 'all'
                ? 'Registered players show up here with their contact details.'
                : 'Try a different search or tournament.'
            }
          />
        </div>
      )}

      <div className="mt-8 space-y-4">
        {shown.map((player) => (
          <Panel key={player.userId} className="p-5">
            <div className="flex flex-wrap items-center gap-3 border-b border-line-soft pb-3">
              <p className="text-lg font-semibold uppercase tracking-[0.08em] text-val-white">
                {player.userName}
              </p>
              {player.isMainAdmin && <Chip tone="live">Main admin</Chip>}
              {player.memberships.some((seat) => seat.role === 'Captain') && (
                <Chip>Captain</Chip>
              )}
            </div>

            <dl className="mt-3 grid gap-3 text-sm sm:grid-cols-3">
              <div>
                <dt className="text-xs uppercase tracking-[0.08em] text-val-muted">Email</dt>
                <dd className="mt-1 break-all">
                  <a
                    href={`mailto:${player.email}`}
                    className="text-val-red underline-offset-4 hover:underline"
                  >
                    {player.email}
                  </a>
                </dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-[0.08em] text-val-muted">Riot ID</dt>
                <dd className="mt-1 text-val-white">{player.riotId}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-[0.08em] text-val-muted">Discord</dt>
                <dd className="mt-1 text-val-white">{player.discordId}</dd>
              </div>
            </dl>

            {player.memberships.length > 0 ? (
              <ul className="mt-3 space-y-1 text-[13px] text-val-muted">
                {player.memberships.map((seat) => (
                  <li key={`${seat.tournamentId}-${seat.teamId}`}>
                    <span className="text-val-white">{seat.teamName}</span> in{' '}
                    {seat.tournamentName}
                    {seat.role === 'Captain' ? ' (captain)' : ''}
                    {seat.teamStatus && seat.teamStatus !== 'Registered' ? (
                      <span className="ml-2">
                        <Chip tone="muted">{seat.teamStatus}</Chip>
                      </span>
                    ) : null}
                  </li>
                ))}
              </ul>
            ) : (
              <p className="mt-3 text-[13px] text-val-muted">Not on a team right now.</p>
            )}
          </Panel>
        ))}
      </div>

      {totalCount > PAGE_SIZE && (
        <div className="mt-8 flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm text-val-muted">
            Page {page} of {pageCount} — {totalCount} players
          </p>
          <div className="flex gap-2">
            <Button size="sm" variant="ghost" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>
              Previous
            </Button>
            <Button size="sm" variant="ghost" disabled={page >= pageCount} onClick={() => setPage((p) => p + 1)}>
              Next
            </Button>
          </div>
        </div>
      )}
    </div>
  )
}
