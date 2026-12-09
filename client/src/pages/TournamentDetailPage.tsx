import { Link, useParams, useSearchParams } from 'react-router-dom'
import { Button, Chip, Panel, SectionTitle } from '../components/ui'
import { bracket, mapPool, rosters, standings, tournaments } from '../lib/mock'

const tabs = ['Overview', 'Teams', 'Bracket'] as const

type Tab = (typeof tabs)[number]

const slugifyTab = (t: Tab) => t.toLowerCase()

function MatchRow({
  a,
  b,
  scoreA,
  scoreB,
  done,
}: {
  a: string
  b: string
  scoreA: number | null
  scoreB: number | null
  done: boolean
}) {
  const aWon = done && (scoreA ?? 0) > (scoreB ?? 0)
  const bWon = done && (scoreB ?? 0) > (scoreA ?? 0)

  return (
    <div className="border border-line-soft bg-surface/40">
      {[
        { name: a, score: scoreA, won: aWon },
        { name: b, score: scoreB, won: bWon },
      ].map((side, i) => (
        <div
          key={i}
          className={[
            'flex items-center justify-between px-3 py-2 text-sm',
            i === 0 ? 'border-b border-line-soft' : '',
            side.won ? 'text-val-white' : 'text-val-muted',
          ].join(' ')}
        >
          <span className={side.won ? 'font-semibold' : ''}>{side.name}</span>
          <span className={`font-display tabular ${side.won ? 'text-val-red' : ''}`}>
            {side.score ?? '-'}
          </span>
        </div>
      ))}
    </div>
  )
}

export default function TournamentDetailPage() {
  const { slug } = useParams()
  const tournament = tournaments.find((t) => t.slug === slug)
  const [params, setParams] = useSearchParams()
  const raw = params.get('tab')
  const tab: Tab = tabs.find((t) => slugifyTab(t) === raw) ?? 'Overview'
  const setTab = (t: Tab) =>
    setParams(t === 'Overview' ? {} : { tab: slugifyTab(t) }, { replace: true })

  if (!tournament) {
    return (
      <div className="mx-auto max-w-6xl px-5 py-20">
        <h1 className="text-4xl">Tournament not found</h1>
        <p className="mt-3 text-val-muted">
          It may have been removed.{' '}
          <Link to="/tournaments" className="text-val-red underline-offset-4 hover:underline">
            Back to tournaments
          </Link>
        </p>
      </div>
    )
  }

  return (
    <div>
      <section className="relative overflow-hidden border-b border-line-soft">
        <div
          className="absolute inset-0"
          style={{
            background: `radial-gradient(90% 120% at 10% 0%, hsl(${tournament.hue} 70% 40% / 0.35), transparent 60%)`,
          }}
        />
        <div className="absolute inset-0 grid-lines opacity-50" />

        <div className="relative mx-auto max-w-6xl px-5 py-14">
          <Link
            to="/tournaments"
            className="text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
          >
            <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
            All tournaments
          </Link>

          <div className="mt-6 flex flex-wrap items-center gap-3">
            <Chip tone={tournament.status === 'Running' ? 'live' : 'soon'}>
              {tournament.status === 'Running' ? 'Live' : tournament.status}
            </Chip>
            <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
              {tournament.format}
            </span>
          </div>

          <h1 className="mt-4 text-6xl md:text-7xl">{tournament.name}</h1>

          <div className="mt-8 flex flex-wrap items-end justify-between gap-6 border-t border-line-soft pt-6">
            <div className="flex gap-10">
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Teams</p>
                <p className="font-display text-2xl tabular">
                  {tournament.teams}
                  <span className="text-val-muted"> / {tournament.slots}</span>
                </p>
              </div>
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Starts</p>
                <p className="font-display text-2xl tabular">
                  {new Date(tournament.startsAt).toLocaleDateString('en-GB', {
                    day: '2-digit',
                    month: 'short',
                    year: 'numeric',
                  })}
                </p>
              </div>
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Format</p>
                <p className="font-display text-2xl">Double elim</p>
              </div>
            </div>

            <Button to="/login" size="md">
              Register team
            </Button>
          </div>
        </div>
      </section>

      <div className="mx-auto max-w-6xl px-5 py-10">
        <div className="flex gap-2 border-b border-line-soft">
          {tabs.map((t) => (
            <button
              key={t}
              onClick={() => setTab(t)}
              className={[
                'relative -mb-px px-4 py-3 font-display text-sm uppercase tracking-[0.18em] transition-colors',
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
                <SectionTitle label="Standings" title="Group stage" />
                <div className="mt-4 overflow-hidden border border-line-soft">
                  <table className="w-full text-sm">
                    <thead>
                      <tr className="bg-surface/70 text-left text-[10px] uppercase tracking-[0.2em] text-val-muted">
                        <th className="px-4 py-3 font-normal">#</th>
                        <th className="px-4 py-3 font-normal">Team</th>
                        <th className="px-4 py-3 text-center font-normal">W</th>
                        <th className="px-4 py-3 text-center font-normal">L</th>
                        <th className="px-4 py-3 text-center font-normal">Map diff</th>
                      </tr>
                    </thead>
                    <tbody>
                      {standings.map((row, i) => (
                        <tr
                          key={row.tag}
                          className="border-t border-line-soft transition-colors hover:bg-surface/60"
                        >
                          <td className="px-4 py-3 font-display tabular text-val-muted">{i + 1}</td>
                          <td className="px-4 py-3">
                            <span className="font-semibold">{row.team}</span>
                            <span className="ml-2 text-xs uppercase tracking-widest text-val-muted">
                              {row.tag}
                            </span>
                          </td>
                          <td className="px-4 py-3 text-center tabular">{row.w}</td>
                          <td className="px-4 py-3 text-center tabular text-val-muted">{row.l}</td>
                          <td className="px-4 py-3 text-center tabular">{row.mapDiff}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>

              <div>
                <SectionTitle label="Rules" title="The short version" />
                <Panel className="mt-4 p-6">
                  <ul className="space-y-3 text-sm text-val-muted">
                    {[
                      'Five players per team, one team per player per tournament.',
                      'Veto starts only with exactly seven active maps.',
                      'No timers in veto. If a captain stalls, the admin moves it.',
                      'The admin enters the score from the uploaded screenshot.',
                      'Rosters lock when registration closes.',
                    ].map((rule) => (
                      <li key={rule} className="flex gap-3">
                        <span className="mt-2 h-1 w-1 shrink-0 bg-val-red" />
                        {rule}
                      </li>
                    ))}
                  </ul>
                </Panel>

                <div className="mt-12">
                  <SectionTitle label="Map pool" title="Seven active" />
                </div>
                <Panel className="mt-4 p-6">
                  <div className="flex flex-wrap gap-2">
                    {mapPool.map((m) => (
                      <span
                        key={m.name}
                        className="border border-line px-3 py-1.5 text-xs uppercase tracking-[0.14em] text-val-muted"
                      >
                        {m.name}
                        <span className="ml-2 tabular text-val-white/40">{m.picked}</span>
                      </span>
                    ))}
                  </div>
                  <p className="mt-4 text-xs leading-relaxed text-val-muted">
                    Veto needs exactly seven maps. The admin keeps the pool current before each
                    draw.
                  </p>
                </Panel>
              </div>
            </div>
          )}

          {tab === 'Teams' && (
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {standings.map((team) => (
                <Panel key={team.tag} className="p-5">
                  <div className="flex items-start justify-between">
                    <div>
                      <p className="font-display text-xl">{team.team}</p>
                      <p className="mt-1 text-xs uppercase tracking-[0.2em] text-val-muted">
                        {team.tag}
                      </p>
                    </div>
                    <span className="font-display text-2xl text-val-muted tabular">
                      {team.w}-{team.l}
                    </span>
                  </div>
                  <ul className="mt-4 space-y-1.5 border-t border-line-soft pt-3 text-xs text-val-white/55">
                    {(rosters[team.tag] ?? []).map((player, i) => (
                      <li key={player} className="flex items-center justify-between">
                        <span className={i === 0 ? 'text-val-white' : ''}>{player}</span>
                        {i === 0 && (
                          <span className="text-[9px] uppercase tracking-[0.2em] text-val-red">
                            Captain
                          </span>
                        )}
                      </li>
                    ))}
                  </ul>
                </Panel>
              ))}
            </div>
          )}

          {tab === 'Bracket' && (
            <div className="overflow-x-auto pb-4">
              <div className="flex min-w-[760px] gap-10">
                {bracket.map((round) => (
                  <div key={round.round} className="flex-1">
                    <div className="mb-4 flex items-baseline justify-between">
                      <p className="font-display text-sm uppercase tracking-[0.18em]">
                        {round.round}
                      </p>
                      <span className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                        BO{round.bestOf}
                      </span>
                    </div>

                    <div className="flex flex-1 flex-col justify-around gap-4">
                      {round.matches.map((m, i) => (
                        <MatchRow key={i} {...m} />
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  )
}
