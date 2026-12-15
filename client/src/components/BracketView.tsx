import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Chip, Panel } from './ui'
import { setRoundTime } from '../api/bracket'
import { session } from '../lib/session'
import type { Bracket, BracketRound, Match } from '../types'

const toLocalInput = (value: string | null) => {
  if (!value) return ''
  const d = new Date(value)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

const tone = (status: Match['status']) =>
  status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'soon' : 'done'

const label = (status: Match['status']) =>
  status === 'AwaitingResult'
    ? 'Ready'
    : status === 'Done'
      ? 'Final'
      : status === 'Bye'
        ? 'Bye'
        : status === 'Forfeit'
          ? 'Forfeit'
          : 'TBD'

function Side({
  name,
  score,
  winner,
  played,
}: {
  name: string | null
  score: number
  winner: boolean
  played: boolean
}) {
  return (
    <div className="flex items-center justify-between gap-3 py-1">
      <span
        className={[
          'truncate text-sm',
          name ? (winner ? 'text-val-white' : 'text-val-white/70') : 'text-val-muted/60',
          winner ? 'font-semibold' : '',
        ].join(' ')}
      >
        {name ?? 'TBD'}
      </span>
      {played && (
        <span
          className={[
            'font-display text-lg tabular leading-none',
            winner ? 'text-val-red' : 'text-val-muted',
          ].join(' ')}
        >
          {score}
        </span>
      )}
    </div>
  )
}

function MatchCard({ match }: { match: Match }) {
  const played = match.status === 'Done' || match.status === 'Forfeit'
  const empty = !match.teamAName && !match.teamBName

  const body = (
    <Panel
      className={[
        'p-4 transition-all duration-200',
        match.status === 'AwaitingResult' ? 'border-val-red/35' : '',
        empty ? 'opacity-60' : '',
        match.teamAName || match.teamBName ? 'hover:border-val-red/50' : '',
      ].join(' ')}
    >
      <div className="mb-2 flex items-center justify-between gap-2">
        <span className="text-[9px] uppercase tracking-[0.2em] text-val-muted">
          BO{match.bestOf} - M{match.positionInRound}
        </span>
        <Chip tone={tone(match.status)}>{label(match.status)}</Chip>
      </div>

      <div className="divide-y divide-line-soft/60 border-t border-line-soft/60 pt-1">
        <Side
          name={match.teamAName}
          score={match.teamAScore}
          winner={played && match.winnerTeamId === match.teamAId}
          played={played}
        />
        <Side
          name={match.teamBName}
          score={match.teamBScore}
          winner={played && match.winnerTeamId === match.teamBId}
          played={played}
        />
      </div>

      {match.scheduledAt && (
        <p className="mt-2 border-t border-line-soft/60 pt-2 text-[10px] uppercase tracking-[0.16em] text-val-muted">
          {new Date(match.scheduledAt).toLocaleString('en-GB', {
            day: '2-digit',
            month: 'short',
            hour: '2-digit',
            minute: '2-digit',
          })}
        </p>
      )}
    </Panel>
  )

  if (empty) return body

  return (
    <Link to={`/matches/${match.id}`} className="block">
      {body}
    </Link>
  )
}

function RoundColumn({ round, onSaved }: { round: BracketRound; onSaved: () => void }) {
  const isAdmin = session.isAdmin()
  // The grand final is drawn as its own column with a synthetic id, so its real round id
  // comes from the match itself.
  const roundId = round.id > 0 ? round.id : round.matches[0]?.roundId
  const [editing, setEditing] = useState(false)
  const [value, setValue] = useState(toLocalInput(round.scheduledAt))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function save(next: string | null) {
    setBusy(true)
    setError('')
    try {
      await setRoundTime(roundId!, next)
      setEditing(false)
      onSaved()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not save the time.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="w-64 shrink-0">
      <div className="mb-3 border-b border-line-soft pb-2">
        <p className="font-display text-sm uppercase tracking-[0.18em] text-val-white">{round.name}</p>
        <p className="mt-1 text-[10px] uppercase tracking-[0.2em] text-val-muted">
          BO{round.bestOf}
          {round.scheduledAt
            ? ` - ${new Date(round.scheduledAt).toLocaleString('en-GB', {
                day: '2-digit',
                month: 'short',
                hour: '2-digit',
                minute: '2-digit',
              })}`
            : ''}
        </p>

        {isAdmin && roundId !== undefined && (
          <div className="mt-2">
            {editing ? (
              <div className="space-y-1">
                <input
                  type="datetime-local"
                  value={value}
                  onChange={(event) => setValue(event.target.value)}
                  className="w-full rounded border border-line bg-ink-deep px-2 py-1 text-[11px] text-val-white"
                />
                <div className="flex gap-2 text-[10px] uppercase tracking-[0.2em]">
                  <button
                    disabled={busy}
                    onClick={() => void save(value ? new Date(value).toISOString() : null)}
                    className="text-val-red disabled:opacity-50"
                  >
                    Save
                  </button>
                  <button disabled={busy} onClick={() => void save(null)} className="text-val-muted">
                    Clear
                  </button>
                  <button
                    disabled={busy}
                    onClick={() => {
                      setEditing(false)
                      setValue(toLocalInput(round.scheduledAt))
                    }}
                    className="text-val-muted"
                  >
                    Cancel
                  </button>
                </div>
                {error && <p className="text-[10px] text-val-red">{error}</p>}
              </div>
            ) : (
              <button
                onClick={() => setEditing(true)}
                className="text-[10px] uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
              >
                {round.scheduledAt ? 'Change round time' : 'Set round time'}
              </button>
            )}
          </div>
        )}
      </div>
      <div className="space-y-3">
        {round.matches.map((match) => (
          <MatchCard key={match.id} match={match} />
        ))}
      </div>
    </div>
  )
}

function Tab({
  active,
  onClick,
  children,
}: {
  active: boolean
  onClick: () => void
  children: React.ReactNode
}) {
  return (
    <button
      onClick={onClick}
      className={[
        'relative -mb-px px-4 py-2.5 font-display text-xs uppercase tracking-[0.18em] transition-colors',
        active ? 'text-val-white' : 'text-val-muted hover:text-val-white',
      ].join(' ')}
    >
      {children}
      {active && <span className="absolute inset-x-0 bottom-0 h-0.5 bg-val-red" />}
    </button>
  )
}

export default function BracketView({ bracket, onSaved }: { bracket: Bracket; onSaved?: () => void }) {
  const afterSave = onSaved ?? (() => window.location.reload())
  const hasLower = bracket.hasLowerBracket && bracket.lowerBracket.length > 0

  const [side, setSide] = useState<'upper' | 'lower'>('upper')
  const [roundId, setRoundId] = useState<number | null>(null)
  const [columns, setColumns] = useState(false)

  const upperRounds: BracketRound[] = bracket.grandFinal
    ? [
        ...bracket.upperBracket,
        {
          id: bracket.grandFinalRoundId ?? -1,
          roundNumber: bracket.upperBracket.length + 1,
          name: 'Grand Final',
          isLowerBracket: false,
          bestOf: bracket.grandFinal.bestOf,
          scheduledAt: bracket.grandFinalRoundScheduledAt ?? bracket.grandFinal.scheduledAt,
          matches: [bracket.grandFinal],
        },
      ]
    : bracket.upperBracket

  const rounds = side === 'lower' ? bracket.lowerBracket : upperRounds
  const active =
    rounds.find((r) => r.id === roundId) ??
    rounds.find((r) => r.matches.some((m) => m.status === 'AwaitingResult')) ??
    rounds[0]

  const switchSide = (next: 'upper' | 'lower') => {
    setSide(next)
    setRoundId(null)
  }

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line-soft">
        <div className="flex gap-1">
          <Tab active={side === 'upper'} onClick={() => switchSide('upper')}>
            Upper bracket
          </Tab>
          {hasLower && (
            <Tab active={side === 'lower'} onClick={() => switchSide('lower')}>
              Lower bracket
            </Tab>
          )}
        </div>

        <button
          onClick={() => setColumns((value) => !value)}
          className="mb-1 text-[10px] uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
        >
          {columns ? 'One round at a time' : 'All rounds side by side'}
        </button>
      </div>

      {columns ? (
        <div className="-mx-1 overflow-x-auto pb-2">
          <div className="flex min-w-max gap-4 px-1">
            {rounds.map((round) => (
              <RoundColumn key={round.id} round={round} onSaved={afterSave} />
            ))}
          </div>
        </div>
      ) : (
        <>
          <div className="-mx-1 flex gap-2 overflow-x-auto px-1 pb-1">
            {rounds.map((round) => (
              <button
                key={round.id}
                onClick={() => setRoundId(round.id)}
                className={[
                  'shrink-0 border px-3 py-2 text-left transition-all duration-200',
                  active?.id === round.id
                    ? 'border-val-red bg-surface-2/60'
                    : 'border-line hover:border-val-red/50',
                ].join(' ')}
              >
                <span className="block font-display text-[11px] uppercase tracking-[0.16em] text-val-white">
                  {round.name}
                </span>
                <span className="mt-0.5 block text-[9px] uppercase tracking-[0.2em] text-val-muted">
                  {round.matches.length} {round.matches.length === 1 ? 'match' : 'matches'} - BO{round.bestOf}
                </span>
              </button>
            ))}
          </div>

          {active && (
            <div>
              <div className="mb-3 flex items-center justify-between">
                <p className="font-display text-lg uppercase tracking-[0.14em] text-val-white">
                  {active.name}
                </p>
                {active.scheduledAt && (
                  <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                    {new Date(active.scheduledAt).toLocaleString('en-GB', {
                      day: '2-digit',
                      month: 'short',
                      hour: '2-digit',
                      minute: '2-digit',
                    })}
                  </p>
                )}
              </div>
              <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {active.matches.map((match) => (
                  <MatchCard key={match.id} match={match} />
                ))}
              </div>
            </div>
          )}
        </>
      )}

      <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
        {bracket.teamCount} teams
        {bracket.bracketGeneratedAt
          ? ` - drawn ${new Date(bracket.bracketGeneratedAt).toLocaleDateString('en-GB', {
              day: '2-digit',
              month: 'short',
            })}`
          : ''}
      </p>
    </div>
  )
}
