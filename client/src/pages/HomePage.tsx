import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import TournamentCard, { TournamentStatusChip, formatDate, formatOf } from '../components/TournamentCard'
import { Button, Chip, EmptyState, SectionTitle, Skeleton, SkeletonRegion, Stat, TournamentCardSkeleton } from '../components/ui'
import { useSession } from '../lib/session'
import { useAdminScope } from '../lib/adminScope'
import { tournamentsQuery } from '../api/tournaments'
import { errorMessage } from '../lib/api'
import { useNow } from '../lib/countdown'
import type { Tournament } from '../types'

const steps = [
  {
    n: '01',
    title: 'Register',
    body: 'Create an account, lock a Riot ID, and build your five before registration closes.',
  },
  {
    n: '02',
    title: 'Draft & veto',
    body: 'The bracket is drawn at random. Captains veto maps live, seven in the pool, no timers.',
  },
  {
    n: '03',
    title: 'Play & climb',
    body: 'Upload the scoreboard in the match room, the admin confirms, and the bracket moves.',
  },
]

export default function HomePage() {
  const signedIn = Boolean(useSession())
  // A main admin cannot play in any tournament: no My team button for
  // them (the tournament page likewise skips loading their teams).
  const { isMainAdmin } = useAdminScope()
  // Shared with the Tournaments page: same query key, same cache entry.
  const { data, isLoading: loading, isError, error } = useQuery(tournamentsQuery)
  const tournaments = data ?? []
  // A failed background refetch keeps the cached list on screen; only a
  // load with nothing to show is an error state.
  const loadError = isError && !data ? errorMessage(error) : ''

  const featured =
    tournaments.find((t) => t.status === 'Running') ??
    tournaments.find((t) => t.registrationOpen) ??
    tournaments.find((t) => t.status !== 'Finished' && t.status !== 'Draft') ??
    tournaments[0] ??
    null
  const teamTotal = tournaments.reduce((sum, t) => sum + t.teamCount, 0)
  const openCount = tournaments.filter((t) => t.registrationOpen).length
  const liveCount = tournaments.filter((t) => t.status === 'Running').length
  const shortlist = [...tournaments]
    .sort((a, b) => {
      const rank = (t: Tournament) =>
        t.status === 'Running' ? 0 : t.registrationOpen ? 1 : t.status === 'Finished' ? 3 : 2
      return rank(a) - rank(b)
    })
    .slice(0, 3)

  return (
    <div>
      {/* hero */}
      <section className="relative overflow-hidden border-b border-line-soft after:absolute after:inset-x-0 after:bottom-0 after:h-px after:bg-gradient-to-r after:from-transparent after:via-val-red/50 after:to-transparent">
        <div className="absolute inset-0 grid-lines opacity-70" />
        <div className="absolute inset-0 vignette" />
        <div
          className="absolute -right-24 top-0 h-full w-[46%] diagonal-lines opacity-40"
          aria-hidden
        />
        <div
          className="absolute -left-40 bottom-[-30%] h-[70%] w-[60%] rotate-[-12deg] bg-gradient-to-r from-val-red/20 to-transparent blur-2xl"
          aria-hidden
        />

        <div className="relative mx-auto max-w-6xl px-5 py-20 md:py-28">
          <div className="grid items-end gap-12 lg:grid-cols-[1.15fr_0.85fr]">
            <div className="animate-rise">
              <div className="flex items-center gap-3">
                <span className="h-px w-10 bg-val-red" />
                <p className="label">Season 01 / Egypt</p>
              </div>

              <h1 className="mt-7 text-6xl leading-[0.94] tracking-[0.01em] sm:text-7xl md:text-[92px]">
                Five players.
                <br />
                <span className="text-outline">One bracket.</span>
                <br />
                <span className="text-val-red [text-shadow:0_0_42px_rgba(255,70,85,0.45)]">No excuses.</span>
              </h1>

              <p className="mt-8 max-w-lg text-base leading-relaxed text-val-muted">
                Community-run Valorant 5v5 tournaments. Random draws, live map veto, results
                confirmed by the admin, and a bracket everyone can follow.
              </p>

              <div className="mt-9 flex flex-wrap items-center gap-3">
                <Button to="/tournaments" size="lg">
                  Browse tournaments
                </Button>
                {signedIn && !isMainAdmin ? (
                  <Button to="/team" size="lg" variant="ghost">
                    My team
                  </Button>
                ) : signedIn ? null : (
                  <Button to="/register" size="lg" variant="ghost">
                    Create an account
                  </Button>
                )}
              </div>
            </div>

            {/* featured panel */}
            <div className="animate-rise [animation-delay:120ms]">
              <div className="panel cut-tl-br border border-line p-6">
                <div className="flex items-center justify-between">
                  <p className="label">Featured</p>
                  {loading ? (
                    <Skeleton className="cut-tr h-6 w-24" />
                  ) : featured ? (
                    <TournamentStatusChip tournament={featured} />
                  ) : (
                    <Chip tone="soon">None yet</Chip>
                  )}
                </div>

                {loading ? (
                  <SkeletonRegion label="Loading featured tournament">
                    <Skeleton className="mt-4 h-8 w-3/4" />
                    <Skeleton className="mt-2.5 h-3 w-1/2" />
                    <div className="mt-6 flex items-center justify-between border-t border-line-soft pt-5">
                      <Skeleton className="h-9 w-16" />
                      <Skeleton className="h-9 w-24" />
                    </div>
                  </SkeletonRegion>
                ) : (
                  <>
                    <h2 className="mt-4 text-3xl">{featured?.name ?? (loadError ? 'Could not load tournaments' : 'No tournament yet')}</h2>
                    <p className="mt-1 text-xs uppercase tracking-[0.08em] text-val-muted">
                      {featured ? formatOf(featured) : loadError}
                    </p>

                    <div className="mt-6 flex items-center justify-between border-t border-line-soft pt-5">
                      <div>
                        <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Teams</p>
                        <p className="font-display text-2xl tabular">{featured?.teamCount ?? 0}</p>
                      </div>
                      <FeaturedRegistration featured={featured} />
                    </div>
                  </>
                )}

                <Button to={featured ? `/tournaments/${featured.slug}` : '/tournaments'} className="mt-6 w-full" size="sm">
                  Open tournament
                </Button>
              </div>
            </div>
          </div>

          {loading ? (
            <SkeletonRegion
              label="Loading tournament stats"
              className="mt-16 grid grid-cols-2 gap-6 border-t border-line-soft pt-8 sm:grid-cols-4"
            >
              {Array.from({ length: 4 }, (_, i) => (
                <div key={i} className="border-l border-line pl-4">
                  <Skeleton className="h-9 w-14" />
                  <Skeleton className="mt-2.5 h-3 w-20" />
                </div>
              ))}
            </SkeletonRegion>
          ) : (
            <div className="mt-16 grid grid-cols-2 gap-6 border-t border-line-soft pt-8 sm:grid-cols-4">
              {/* A failed load is unknown, not zero. */}
              <Stat value={loadError ? '—' : String(tournaments.length)} label="Tournaments" />
              <Stat value={loadError ? '—' : String(teamTotal)} label="Teams" />
              <Stat value={loadError ? '—' : String(openCount)} label="Open now" />
              <Stat value={loadError ? '—' : String(liveCount)} label="Live now" />
            </div>
          )}
        </div>
      </section>

      {/* open tournaments */}
      <section className="mx-auto max-w-6xl px-5 py-16">
        <SectionTitle
          label="Season 01"
          title="Get your five in"
          action={
            <Link
              to="/tournaments"
              className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
            >
              All tournaments
              <span className="ml-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-t border-r border-current" aria-hidden />
            </Link>
          }
        />

        {loading ? (
          <SkeletonRegion label="Loading tournaments" className="mt-8 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {Array.from({ length: 3 }, (_, i) => (
              <TournamentCardSkeleton key={i} />
            ))}
          </SkeletonRegion>
        ) : loadError ? (
          <p className="mt-8 text-sm text-val-muted">
            Could not load tournaments. {loadError}
          </p>
        ) : shortlist.length === 0 ? (
          <div className="mt-8">
            <EmptyState
              title="No tournaments yet"
              hint="Nothing is on the board right now. The next one shows up here as soon as it is announced."
            />
          </div>
        ) : (
          <div className="mt-8 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {shortlist.map((t) => (
              <TournamentCard key={t.id} tournament={t} />
            ))}
          </div>
        )}
      </section>

      {/* how it works */}
      <section className="border-y border-line-soft bg-ink-2">
        <div className="mx-auto max-w-6xl px-5 py-16">
          <SectionTitle label="How it runs" title="Three steps, no drama" />

          <div className="mt-10 grid gap-8 md:grid-cols-3">
            {steps.map((s) => (
              <div key={s.n} className="group relative border-l border-line pl-6 transition-colors hover:border-val-red/60">
                <span aria-hidden className="ghost-number pointer-events-none absolute -top-7 right-0 font-display text-[64px] font-bold leading-none">{s.n}</span>
                <h3 className="relative text-xl">{s.title}</h3>
                <p className="relative mt-2 text-sm leading-relaxed text-val-muted">{s.body}</p>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* closing */}
      <section className="mx-auto max-w-6xl px-5 py-20">
        <div className="panel cut-tl-br relative overflow-hidden border border-line px-8 py-14 text-center">
          <div className="absolute inset-0 diagonal-lines opacity-20" aria-hidden />
          <div className="relative">
            <h2 className="text-4xl md:text-5xl">
              Ready to <span className="text-val-red">queue up?</span>
            </h2>
            <p className="mx-auto mt-4 max-w-md text-sm text-val-muted">
              Registration takes two minutes with your email and password. You only need five players.
            </p>
            <div className="mt-8 flex justify-center">
              <Button to="/tournaments" size="lg">
                Find a tournament
              </Button>
            </div>
          </div>
        </div>
      </section>
    </div>
  )
}

// Leaf on the shared 1s tick, same rule as the tournament page: once
// registration has closed the featured card says Closed instead of a
// deadline nobody can act on. Featured prefers a Running tournament, so
// without this the home page usually showed a close date in the past.
function FeaturedRegistration({ featured }: { featured: Tournament | null }) {
  const now = useNow()
  const { label, value } = !featured
    ? { label: 'Closes', value: formatDate(undefined) }
    : featured.status === 'Running' ||
        featured.status === 'Finished' ||
        featured.bracketGeneratedAt ||
        now >= new Date(featured.registrationCloseAt).getTime()
      ? { label: 'Registration', value: 'Closed' }
      : now < new Date(featured.registrationOpenAt).getTime()
        ? { label: 'Opens', value: formatDate(featured.registrationOpenAt) }
        : { label: 'Closes', value: formatDate(featured.registrationCloseAt) }
  return (
    <div>
      <p className="text-xs uppercase tracking-[0.08em] text-val-muted">{label}</p>
      <p className="font-display text-2xl tabular">{value}</p>
    </div>
  )
}
