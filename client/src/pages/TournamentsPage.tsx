import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import TournamentCard from '../components/TournamentCard'
import { Button, EmptyState, SkeletonRegion, TournamentCardSkeleton } from '../components/ui'
import { tournamentsQuery } from '../api/tournaments'
import { errorMessage } from '../lib/api'
import type { TournamentStatus } from '../types'

const filters: Array<{ key: 'all' | TournamentStatus; label: string }> = [
  { key: 'all', label: 'All' },
  { key: 'Registration', label: 'Open' },
  { key: 'Running', label: 'Live' },
  { key: 'Finished', label: 'Finished' },
]

export default function TournamentsPage() {
  const [filter, setFilter] = useState<'all' | TournamentStatus>('all')
  const [query, setQuery] = useState('')
  // Shared with the Home page: same query key, same cache entry.
  const { data, isLoading: loading, isError, error: queryError } = useQuery(tournamentsQuery)
  const tournaments = data ?? []
  // A failed background refetch keeps the cached list on screen; only a
  // load with nothing to show is an error state.
  const error = isError && !data ? errorMessage(queryError) : ''

  const search = query.trim().toLowerCase()
  const list = tournaments.filter(
    (t) =>
      (filter === 'all' ||
        (filter === 'Registration' ? t.registrationOpen : t.status === filter)) &&
      (search === '' || t.name.toLowerCase().includes(search)),
  )

  return (
    <div className="mx-auto max-w-6xl px-5 py-14">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Tournaments</p>
      </div>
      <h1 className="mt-5 text-5xl md:text-6xl">Pick your bracket</h1>

      <div className="mt-8 flex flex-wrap items-end justify-between gap-4 border-b border-line-soft pb-4">
        <div className="flex flex-wrap gap-2">
          {filters.map((f) => {
            const active = filter === f.key
            return (
              <button
                key={f.key}
                onClick={() => setFilter(f.key)}
                className={[
                  'cut-tr px-4 py-2 text-xs uppercase tracking-[0.08em] transition-colors',
                  active
                    ? 'bg-val-red text-ink-deep'
                    : 'border border-line text-val-muted hover:border-val-red hover:text-val-red',
                ].join(' ')}
              >
                {f.label}
              </button>
            )
          })}
        </div>

        <div className="relative w-full sm:w-72">
          <svg
            viewBox="0 0 24 24"
            className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-val-muted"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.8"
            strokeLinecap="square"
            aria-hidden
          >
            <circle cx="10.5" cy="10.5" r="6.5" />
            <path d="m15.5 15.5 5 5" />
          </svg>
          <input
            type="search"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search tournaments"
            aria-label="Search tournaments by name"
            className="h-[42px] w-full border border-line bg-ink-deep/70 pl-10 pr-10 text-sm font-medium text-val-white shadow-[inset_0_1px_0_rgba(255,255,255,0.04)] outline-none transition-all duration-200 placeholder:text-val-muted/45 hover:border-val-muted/40 focus:border-val-red focus:bg-ink-2 focus:shadow-[inset_2px_0_0_0_var(--color-val-red),0_0_0_3px_rgba(255,70,85,0.14)] [&::-webkit-search-cancel-button]:hidden"
          />
          {query !== '' && (
            <button
              type="button"
              aria-label="Clear search"
              onClick={() => setQuery('')}
              className="absolute right-2 top-1/2 flex h-7 w-7 -translate-y-1/2 items-center justify-center text-val-muted transition-colors hover:text-val-red"
            >
              <svg
                viewBox="0 0 16 16"
                className="h-3.5 w-3.5"
                fill="none"
                stroke="currentColor"
                strokeWidth="1.8"
                strokeLinecap="square"
                aria-hidden
              >
                <path d="m3 3 10 10M13 3 3 13" />
              </svg>
            </button>
          )}
        </div>
      </div>

      {!loading && !error && search !== '' && list.length > 0 && (
        <p className="mt-5 text-xs uppercase tracking-[0.08em] text-val-muted">
          {list.length} {list.length === 1 ? 'tournament matches' : 'tournaments match'}{' '}
          <span className="text-val-white">&ldquo;{query.trim()}&rdquo;</span>
        </p>
      )}

      <div className="mt-8">
        {loading ? (
          <SkeletonRegion label="Loading tournaments" className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {Array.from({ length: 6 }, (_, i) => (
              <TournamentCardSkeleton key={i} />
            ))}
          </SkeletonRegion>
        ) : error ? (
          <EmptyState title="Could not load" hint={error} />
        ) : list.length === 0 && search !== '' ? (
          <EmptyState
            title={`No tournaments match "${query.trim()}"`}
            hint={
              filter === 'all'
                ? 'Check the spelling, or clear the search to see every tournament.'
                : 'Nothing in this tab matches. Clear the search, or check the other tabs.'
            }
            action={
              <Button size="sm" variant="ghost" onClick={() => setQuery('')}>
                Clear search
              </Button>
            }
          />
        ) : list.length === 0 ? (
          <EmptyState
            title="Nothing here yet"
            hint="No tournament in this state right now. Check the other tabs."
          />
        ) : (
          <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {list.map((t) => (
              <TournamentCard key={t.id} tournament={t} />
            ))}
          </div>
        )}
      </div>
    </div>
  )
}