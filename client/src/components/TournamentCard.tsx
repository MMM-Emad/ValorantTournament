import { Link } from 'react-router-dom'
import type { TournamentCard as T } from '../lib/mock'
import { Chip } from './ui'

const toneFor = (status: T['status']) =>
  status === 'Running' ? 'live' : status === 'Registration' ? 'soon' : 'done'

const labelFor = (status: T['status']) =>
  status === 'Running' ? 'Live now' : status === 'Registration' ? 'Open' : status

export default function TournamentCard({ tournament }: { tournament: T }) {
  const { name, slug, status, teams, slots, startsAt, format, hue } = tournament
  const date = new Date(startsAt).toLocaleDateString('en-GB', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
  })
  const filled = slots ? Math.min(1, teams / slots) : 0
  const left = Math.max(0, slots - teams)

  return (
    <Link
      to={`/tournaments/${slug}`}
      className="group flex flex-col cut-tl-br border border-line bg-surface/50 transition-all duration-300 hover:-translate-y-1 hover:border-val-red/70 hover:bg-surface"
    >
      <div className="relative h-28 overflow-hidden">
        <div
          className="absolute inset-0 transition-transform duration-500 group-hover:scale-105"
          style={{
            background: `radial-gradient(120% 140% at 15% 10%, hsl(${hue} 70% 42% / 0.55), transparent 60%), linear-gradient(135deg, #16212b 0%, #0b131b 100%)`,
          }}
        />
        <div className="absolute inset-0 grid-lines opacity-60" />
        <div className="absolute inset-0 bg-gradient-to-t from-surface via-transparent to-transparent" />

        <div className="absolute left-4 top-4">
          <Chip tone={toneFor(status)}>{labelFor(status)}</Chip>
        </div>

        <div className="absolute bottom-2 right-4 font-display text-5xl leading-none text-val-white/10 tabular">
          {String(tournament.id).padStart(2, '0')}
        </div>
      </div>

      <div className="flex flex-1 flex-col px-5 pb-5 pt-2">
        <h3 className="text-2xl transition-colors group-hover:text-val-red">{name}</h3>
        <p className="mt-1 text-[11px] uppercase tracking-[0.18em] text-val-muted">{format}</p>

        <div className="mt-5 flex items-center justify-between text-[11px] uppercase tracking-[0.2em]">
          <span className="text-val-muted">Starts</span>
          <span className="tabular text-val-white/80">{date}</span>
        </div>

        <div className="mt-auto pt-5">
          <div className="flex items-end justify-between">
            <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Teams</p>
            <p className="font-display text-lg leading-none tabular">
              <span className={teams >= slots ? 'text-val-red' : 'text-val-white'}>{teams}</span>
              <span className="text-val-muted"> / {slots}</span>
            </p>
          </div>

          <div className="mt-2 h-[3px] w-full overflow-hidden bg-line-soft">
            <div
              className={`h-full transition-all duration-500 ${
                teams >= slots ? 'bg-val-red' : 'bg-val-red/70'
              }`}
              style={{ width: `${filled * 100}%` }}
            />
          </div>

          <p className="mt-2 text-[10px] uppercase tracking-[0.2em] text-val-muted">
            {status === 'Registration'
              ? left > 0
                ? `${left} ${left === 1 ? 'slot' : 'slots'} left`
                : 'Registration full'
              : status === 'Running'
                ? 'Bracket in progress'
                : status === 'Finished'
                  ? 'Final standings published'
                  : 'Draft, not announced'}
          </p>
        </div>
      </div>
    </Link>
  )
}
