import { useLayoutEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { Chip } from './ui'
import { setRoundTime } from '../api/bracket'
import { errorMessage } from '../lib/api'
import { toast } from '../lib/toast'
import { useAdminScope } from '../lib/adminScope'
import type { Bracket, BracketRound, Match } from '../types'

const toLocalInput = (value: string | null) => {
  if (!value) return ''
  const d = new Date(value)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

const stamp = (value: string) =>
  new Date(value).toLocaleString('en-GB', {
    day: '2-digit',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
  })

const tone = (status: Match['status']) =>
  status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'soon' : 'done'

const label = (status: Match['status']) =>
  status === 'AwaitingResult'
    ? 'Ready'
    : status === 'Done'
      ? 'Finished'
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
    <div
      className={[
        'flex items-center justify-between gap-3 py-1.5 text-[13px] font-bold uppercase tracking-[0.05em]',
        winner ? '-ml-2.5 border-l-2 border-val-red bg-gradient-to-r from-val-red/12 to-transparent pl-2' : '',
        name ? (winner ? 'text-val-white' : 'text-val-muted') : 'text-val-muted/50',
      ].join(' ')}
    >
      <span className="truncate">{name ?? 'TBD'}</span>
      <span className={`tabular ${winner ? 'text-val-white' : 'text-val-muted'}`}>
        {played ? score : '-'}
      </span>
    </div>
  )
}

function MatchCard({ match, connector }: { match: Match; connector: boolean }) {
  const played = match.status === 'Done' || match.status === 'Forfeit'
  const empty = !match.teamAName && !match.teamBName

  const body = (
    <div
      data-bracket-card
      className={[
        'panel-flat cut-tr relative border px-4 py-3 transition-all duration-200',
        match.status === 'AwaitingResult' ? 'border-val-red/45 shadow-[0_0_24px_rgba(255,70,85,0.10)]' : 'border-line',
        empty ? 'opacity-60' : '',
        match.teamAName || match.teamBName ? 'hover:-translate-y-0.5 hover:border-val-red/60' : '',
      ].join(' ')}
    >
      {connector && (
        <span aria-hidden className="absolute -right-6 top-1/2 h-px w-6 bg-line" />
      )}

      <div className="flex items-center justify-between gap-2">
        <span className="text-[12px] uppercase tracking-[0.18em] text-val-muted/70">
          BO{match.bestOf} - M{match.positionInRound}
        </span>
        <Chip tone={tone(match.status)}>{label(match.status)}</Chip>
      </div>

      <div className="mt-2 divide-y divide-line-soft/70 border-t border-line-soft/70">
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
        <p className="mt-2 border-t border-line-soft/70 pt-2 text-[12px] uppercase tracking-[0.16em] text-val-muted/70">
          {stamp(match.scheduledAt)}
        </p>
      )}
    </div>
  )

  if (empty) return body

  return (
    <Link to={`/matches/${match.id}`} className="block">
      {body}
    </Link>
  )
}

function RoundColumn({
  round,
  onSaved,
  connector,
  tournamentId,
}: {
  round: BracketRound
  onSaved: () => void
  connector: boolean
  tournamentId: number
}) {
  // Round times are a tournament admin's to set, on their own tournament.
  const { canManage } = useAdminScope()
  const isAdmin = canManage(tournamentId)
  // The grand final is drawn as its own column with a synthetic id, so its real round id
  // comes from the match itself.
  const roundId = round.id > 0 ? round.id : round.matches[0]?.roundId
  const [editing, setEditing] = useState(false)
  const [value, setValue] = useState(toLocalInput(round.scheduledAt))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  // The connector has to stop at the middle of the first and last card, so it is
  // measured instead of guessed with percentages.
  const cardsRef = useRef<HTMLDivElement | null>(null)
  const [spine, setSpine] = useState<{ top: number; height: number } | null>(null)
  const linked = connector && round.matches.length > 1

  useLayoutEffect(() => {
    if (!linked) {
      setSpine(null)
      return
    }
    const box = cardsRef.current
    if (!box) return

    const measure = () => {
      const cards = box.querySelectorAll<HTMLElement>('[data-bracket-card]')
      if (cards.length < 2) {
        setSpine(null)
        return
      }
      const outer = box.getBoundingClientRect()
      const first = cards[0].getBoundingClientRect()
      const last = cards[cards.length - 1].getBoundingClientRect()
      const top = first.top + first.height / 2 - outer.top
      const bottom = last.top + last.height / 2 - outer.top
      const height = Math.max(0, bottom - top)
      setSpine((prev) =>
        prev && Math.abs(prev.top - top) < 0.5 && Math.abs(prev.height - height) < 0.5
          ? prev
          : { top, height },
      )
    }

    measure()
    const observer = new ResizeObserver(measure)
    observer.observe(box)
    box.querySelectorAll('[data-bracket-card]').forEach((card) => observer.observe(card))
    window.addEventListener('resize', measure)
    return () => {
      observer.disconnect()
      window.removeEventListener('resize', measure)
    }
  }, [linked, round.id, round.matches.length])

  async function save(next: string | null) {
    setBusy(true)
    setError('')
    try {
      await setRoundTime(roundId!, next)
      setEditing(false)
      toast.success(next ? 'Round time saved.' : 'Round time cleared.')
      onSaved()
    } catch (e) {
      setError(e instanceof Error ? errorMessage(e) : 'Could not save the time.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="flex min-w-[15rem] flex-1 flex-col">
      <div className="border-b border-white/10 pb-2.5">
        <p className="text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted/70">
          {round.name}
        </p>
        <p className="mt-1 text-[12px] uppercase tracking-[0.16em] text-val-muted/70">
          BO{round.bestOf}
          {round.scheduledAt ? ` - ${stamp(round.scheduledAt)}` : ''}
        </p>

        {isAdmin && roundId !== undefined && (
          <div className="mt-2">
            {editing ? (
              <div className="space-y-1">
                <input
                  type="datetime-local"
                  value={value}
                  onChange={(event) => setValue(event.target.value)}
                  className="w-full border border-line bg-ink-deep px-2 py-1 text-[12px] text-val-white"
                />
                <div className="flex gap-2 text-[12px] uppercase tracking-[0.2em]">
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
                {error && <p className="text-[12px] text-val-red">{error}</p>}
              </div>
            ) : (
              <button
                onClick={() => setEditing(true)}
                className="text-[12px] uppercase text-val-muted/70 transition-colors hover:text-val-red"
              >
                {round.scheduledAt ? 'Change round time' : 'Set round time'}
              </button>
            )}
          </div>
        )}
      </div>

      <div ref={cardsRef} className="relative flex flex-1 flex-col justify-around gap-4 pt-4">
        {linked && spine && (
          <span
            aria-hidden
            className="absolute -right-6 w-px bg-line"
            style={{ top: spine.top, height: spine.height }}
          />
        )}
        {round.matches.map((match) => (
          <MatchCard key={match.id} match={match} connector={linked} />
        ))}
      </div>
    </div>
  )
}

export default function BracketView({ bracket, onSaved }: { bracket: Bracket; onSaved?: () => void }) {
  const afterSave = onSaved ?? (() => window.location.reload())
  const hasLower = bracket.hasLowerBracket && bracket.lowerBracket.length > 0

  const [side, setSide] = useState<'upper' | 'lower'>('upper')
  const [roundId, setRoundId] = useState<number | null>(null)
  const [columns, setColumns] = useState(true)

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
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4 border-b border-line pb-4">
        <div className="flex flex-wrap items-center gap-4">
          <p className="text-xs font-bold uppercase tracking-[0.14em] text-val-red">
            {bracket.hasLowerBracket ? 'Double elimination' : 'Single elimination'}
          </p>

          <div className="flex items-center gap-1.5">
            <button
              onClick={() => switchSide('upper')}
              className={[
                'px-3.5 py-2 text-[12px] font-bold uppercase tracking-[0.12em] transition-colors',
                side === 'upper' ? 'bg-val-red text-white' : 'text-val-muted hover:text-val-white',
              ].join(' ')}
            >
              Upper bracket
            </button>
            {hasLower && (
              <button
                onClick={() => switchSide('lower')}
                className={[
                  'px-3.5 py-2 text-[12px] font-bold uppercase tracking-[0.12em] transition-colors',
                  side === 'lower' ? 'bg-val-red text-white' : 'text-val-muted hover:text-val-white',
                ].join(' ')}
              >
                Lower bracket
              </button>
            )}
          </div>
        </div>

        <button
          onClick={() => setColumns((value) => !value)}
          className="group inline-flex items-center gap-2.5 text-[12px] font-bold uppercase text-val-red transition-colors hover:text-val-white"
        >
          {columns ? 'One round at a time' : 'All rounds side by side'}
          <span aria-hidden className="transition-transform duration-200 group-hover:translate-x-1">
            &rarr;
          </span>
        </button>
      </div>

      {columns ? (
        <div className="-mx-1 overflow-x-auto pb-2">
          <div className="flex gap-12 px-1">
            {rounds.map((round, index) => (
              <RoundColumn
                key={round.id}
                round={round}
                onSaved={afterSave}
                connector={index < rounds.length - 1}
                tournamentId={bracket.tournamentId}
              />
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
                  'shrink-0 border px-3 py-2 text-left transition-colors duration-200',
                  active?.id === round.id
                    ? 'border-val-red bg-surface-2 text-val-white'
                    : 'border-line text-val-muted hover:border-val-red/50 hover:text-val-white',
                ].join(' ')}
              >
                <span className="block text-[12px] font-bold uppercase tracking-[0.14em]">
                  {round.name}
                </span>
                <span className="mt-1 block text-[12px] uppercase tracking-[0.16em] text-val-muted/70">
                  {round.matches.length} {round.matches.length === 1 ? 'match' : 'matches'} - BO
                  {round.bestOf}
                </span>
              </button>
            ))}
          </div>

          {active && (
            <div>
              <div className="flex items-end justify-between gap-4 border-b border-white/10 pb-2.5">
                <p className="text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted/70">
                  {active.name}
                </p>
                {active.scheduledAt && (
                  <p className="text-[12px] uppercase tracking-[0.16em] text-val-muted/70">
                    {stamp(active.scheduledAt)}
                  </p>
                )}
              </div>
              <div className="mt-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {active.matches.map((match) => (
                  <MatchCard key={match.id} match={match} connector={false} />
                ))}
              </div>
            </div>
          )}
        </>
      )}

      <p className="text-[12px] uppercase text-val-muted/70">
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
