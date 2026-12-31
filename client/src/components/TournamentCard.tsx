import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import type { Tournament } from '../types'
import { Chip, ShareIcon, TrophyIcon } from './ui'
import { Countdown } from './Countdown'
import { useNow } from '../lib/countdown'
import { shareTournament } from '../lib/share'

const HUE_PALETTE = [352, 196, 268, 32]

const toneFor = (status: Tournament['status']) =>
  status === 'Running' ? 'live' : status === 'Registration' ? 'soon' : 'done'

const labelFor = (tournament: Tournament, now: number) =>
  tournament.status === 'Running'
    ? 'Live now'
    : tournament.status === 'Registration' &&
        now < new Date(tournament.registrationOpenAt).getTime()
      ? 'Upcoming'
      : tournament.status === 'Registration' &&
          !tournament.bracketGeneratedAt &&
          now < new Date(tournament.registrationCloseAt).getTime()
        ? 'Open'
        : tournament.status === 'Registration'
          ? 'Closed'
          : tournament.status

// Leaf on the shared tick so the badge flips Upcoming -> Open -> Closed
// while the list sits open, without re-rendering every card each second.
export function TournamentStatusChip({ tournament }: { tournament: Tournament }) {
  const now = useNow()
  return <Chip tone={toneFor(tournament.status)}>{labelFor(tournament, now)}</Chip>
}

export function formatOf(tournament: Tournament | null | undefined) {
  if (!tournament) return ''
  return tournament.hasLowerBracket ? 'Double elimination' : 'Single elimination'
}

export function formatDate(value: string | null | undefined) {
  if (!value) return '-'
  return new Date(value).toLocaleString('en-GB', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  })
}

// "Opens in 2d 4h" before registration starts, "Closes in 3h 12m" while it
// runs, nothing once it has closed or the tournament moved on. A leaf
// component so the shared 1s tick re-renders this line only, not the card
// (or detail header) around it.
export function RegistrationCountdown({
  tournament,
  className = '',
  fallback = null,
}: {
  tournament: Tournament
  className?: string
  fallback?: ReactNode
}) {
  const now = useNow()
  const opensAt = new Date(tournament.registrationOpenAt).getTime()

  if ((tournament.status === 'Draft' || tournament.status === 'Registration') && opensAt > now) {
    return <Countdown target={tournament.registrationOpenAt} label="Opens in" className={className} />
  }
  if (tournament.status === 'Registration' && !tournament.bracketGeneratedAt) {
    // Past the close time this reads "Registration closed" instead of
    // vanishing, so a countdown watched down to zero never flips back to a
    // stale "open" label.
    return (
      <Countdown
        target={tournament.registrationCloseAt}
        label="Closes in"
        pastLabel="Registration closed"
        className={className}
      />
    )
  }
  return <>{fallback}</>
}

export default function TournamentCard({ tournament }: { tournament: Tournament }) {
  const { id, name, slug, status, teamCount, bannerUrl, championName } = tournament
  const hue = HUE_PALETTE[id % HUE_PALETTE.length]

  return (
    <div className="panel group relative flex flex-col cut-tl-br border border-line transition-all duration-300 hover:-translate-y-1.5 hover:border-val-red/70 hover:drop-shadow-[0_22px_36px_rgba(255,70,85,0.16)] has-[:focus-visible]:border-val-red">
      {/* Stretched link: the whole card navigates, and the share button
          below is a sibling above it instead of a <button> nested inside
          an <a> (invalid HTML, flaky taps on mobile). */}
      <Link
        to={`/tournaments/${slug}`}
        aria-label={name}
        className="absolute inset-0 z-[1] outline-none"
      />
      {/* -mb-px overlaps the card body by a pixel: without it the seam
          under the banner anti-aliases into a visible line while the card
          lifts and the banner zooms on hover. The zoom lives on a wrapper
          that bleeds past every edge and carries the gradient with the
          image, so no layer edge ever sits inside the banner. */}
      <div className="relative -mb-px h-32 overflow-hidden bg-surface">
        <div className="absolute -inset-2 transition-transform duration-500 will-change-transform group-hover:scale-105">
          {bannerUrl ? (
            <>
              <img
                src={bannerUrl}
                alt=""
                loading="lazy"
                className="absolute inset-0 h-full w-full object-cover"
              />
              <div className="absolute inset-0 bg-gradient-to-t from-surface via-surface/35 to-ink-deep/70" />
            </>
          ) : (
            <>
              <div
                className="absolute inset-0"
                style={{
                  background: `radial-gradient(120% 140% at 15% 10%, hsl(${hue} 70% 42% / 0.55), transparent 60%), linear-gradient(135deg, #1c1c1c 0%, #0c0c0c 100%)`,
                }}
              />
              <div className="absolute inset-0 grid-lines opacity-60" />
              <div className="absolute inset-0 bg-gradient-to-t from-surface via-transparent to-transparent" />
            </>
          )}
        </div>

        <div className="absolute left-4 top-4">
          <TournamentStatusChip tournament={tournament} />
        </div>

        {/* The card itself is a link; the share button stops the click from
            navigating and copies this tournament's URL instead. */}
        <button
          type="button"
          aria-label={`Share ${name}`}
          title="Share"
          onClick={(e) => {
            e.preventDefault()
            e.stopPropagation()
            void shareTournament(slug)
          }}
          className="cut-tr absolute right-4 top-4 z-[2] flex h-8 w-8 items-center justify-center bg-ink-deep/60 text-val-white/80 backdrop-blur transition-colors hover:bg-val-red hover:text-white focus-visible:bg-val-red focus-visible:text-white"
        >
          <ShareIcon className="h-3.5 w-3.5" />
        </button>
      </div>

      <div className="flex flex-1 flex-col px-5 pb-5 pt-2">
        <h3 className="text-2xl transition-colors group-hover:text-val-red">{name}</h3>
        <p className="mt-1 text-xs uppercase tracking-[0.08em] text-val-muted">
          {formatOf(tournament)}
        </p>

        <CardRegistrationDate tournament={tournament} />

        <div className="mt-auto pt-5">
          <div className="flex items-end justify-between">
            <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Teams</p>
            <p className="text-lg leading-none tabular text-val-white">{teamCount}</p>
          </div>

          {status === 'Finished' && championName ? (
            <p className="mt-3 flex items-center gap-2 text-xs uppercase tracking-[0.08em] text-val-red">
              <TrophyIcon className="h-3.5 w-3.5" />
              <span className="truncate">Champions: {championName}</span>
            </p>
          ) : (
            <p className="mt-3 text-xs uppercase tracking-[0.08em] text-val-muted">
              <RegistrationCountdown
                tournament={tournament}
                className="text-val-red"
                fallback={
                  // Registration reaches the fallback only once the
                  // bracket is drawn (before that the countdown shows
                  // Opens/Closes in), so this line must agree with the
                  // Closed chip and date row above it, not reopen it.
                  status === 'Registration'
                    ? 'Registration closed'
                    : status === 'Running'
                      ? 'Bracket in progress'
                      : status === 'Finished'
                        ? 'Final results published'
                        : 'Draft, not announced'
                }
              />
            </p>
          )}
        </div>
      </div>
    </div>
  )
}

// Leaf on the shared 1s tick, same rule as the tournament page and the home
// featured card: once registration has closed the card says Closed instead
// of a deadline in the past, and a started tournament dates from the bracket
// draw, not from when registration closed.
function CardRegistrationDate({ tournament }: { tournament: Tournament }) {
  const now = useNow()
  const { label, value } =
    tournament.status === 'Running' || tournament.status === 'Finished'
      ? {
          label: 'Started',
          value: formatDate(tournament.bracketGeneratedAt ?? tournament.registrationCloseAt),
        }
      : tournament.bracketGeneratedAt ||
          now >= new Date(tournament.registrationCloseAt).getTime()
        ? { label: 'Registration', value: 'Closed' }
        : now < new Date(tournament.registrationOpenAt).getTime()
          ? { label: 'Registration opens', value: formatDate(tournament.registrationOpenAt) }
          : { label: 'Registration closes', value: formatDate(tournament.registrationCloseAt) }
  return (
    <div className="mt-5 flex items-center justify-between border-t border-line-soft pt-4 text-xs uppercase tracking-[0.08em]">
      <span className="text-val-muted">{label}</span>
      <span className="tabular text-val-white/80">{value}</span>
    </div>
  )
}
