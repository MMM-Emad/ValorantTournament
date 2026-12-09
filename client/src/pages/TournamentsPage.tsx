import { useState } from 'react'
import TournamentCard from '../components/TournamentCard'
import { EmptyState } from '../components/ui'
import { tournaments, type TournamentStatus } from '../lib/mock'

const filters: Array<{ key: 'all' | TournamentStatus; label: string }> = [
  { key: 'all', label: 'All' },
  { key: 'Registration', label: 'Open' },
  { key: 'Running', label: 'Live' },
  { key: 'Finished', label: 'Finished' },
]

export default function TournamentsPage() {
  const [filter, setFilter] = useState<'all' | TournamentStatus>('all')
  const list = filter === 'all' ? tournaments : tournaments.filter((t) => t.status === filter)

  return (
    <div className="mx-auto max-w-6xl px-5 py-14">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Tournaments</p>
      </div>
      <h1 className="mt-5 text-5xl md:text-6xl">Pick your bracket</h1>

      <div className="mt-8 flex flex-wrap gap-2 border-b border-line-soft pb-4">
        {filters.map((f) => {
          const active = filter === f.key
          return (
            <button
              key={f.key}
              onClick={() => setFilter(f.key)}
              className={[
                'cut-tr px-4 py-2 font-display text-xs uppercase tracking-[0.18em] transition-colors',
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

      <div className="mt-8">
        {list.length === 0 ? (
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
