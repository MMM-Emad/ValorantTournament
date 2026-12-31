import { memo, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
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
  placeholder = 'TBD',
}: {
  name: string | null
  score: number
  winner: boolean
  played: boolean
  placeholder?: string
}) {
  return (
    <div
      className={[
        'flex items-center justify-between gap-3 py-1.5 text-[13px] font-semibold uppercase tracking-[0.08em]',
        winner ? '-ml-2.5 border-l-2 border-val-red bg-gradient-to-r from-val-red/12 to-transparent pl-2' : '',
        name ? (winner ? 'text-val-white' : 'text-val-muted') : 'text-val-muted/50',
      ].join(' ')}
    >
      <span className="truncate">{name ?? placeholder}</span>
      <span className={`tabular ${winner ? 'text-val-white' : 'text-val-muted'}`}>
        {played ? score : '-'}
      </span>
    </div>
  )
}

const MatchCard = memo(function MatchCard({
  match,
  connector,
  highlighted = false,
}: {
  match: Match
  connector: boolean
  highlighted?: boolean
}) {
  // A bye is not a match anyone plays: leave its slot empty so the
  // bracket keeps its shape without a card saying so. A plain spacer
  // holds roughly a card's height — at 300 teams there are 200+ byes,
  // and building the full card element tree for each, only to throw it
  // away below, was pure weight. The column's justify-around absorbs
  // the small height difference.
  if (match.status === 'Bye')
    return <div aria-hidden className={match.scheduledAt ? 'h-40' : 'h-32'} />

  const played = match.status === 'Done' || match.status === 'Forfeit'
  // A live series shows map wins: teamAScore/teamBScore are the decided
  // result from the log and stay 0-0 until the series ends, so reading
  // them mid-series froze the card at whatever a map removal last logged.
  const live = !played && match.teamAMapWins + match.teamBMapWins > 0
  const scoreA = played ? match.teamAScore : match.teamAMapWins
  const scoreB = played ? match.teamBScore : match.teamBMapWins
  const empty = !match.teamAName && !match.teamBName

  const body = (
    <div
      data-bracket-card
      className={[
        'panel-flat cut-tr relative border px-4 py-3 transition-all duration-200',
        highlighted
          ? 'border-val-red shadow-[0_0_0_2px_rgba(255,70,85,0.55)]'
          : match.status === 'AwaitingResult'
            ? 'border-val-red/45 shadow-[0_0_24px_rgba(255,70,85,0.10)]'
            : 'border-line',
        empty ? 'opacity-60' : '',
        match.teamAName || match.teamBName ? 'hover:-translate-y-0.5 hover:border-val-red/60' : '',
      ].join(' ')}
    >
      {connector && (
        <span aria-hidden className="absolute -right-6 top-1/2 h-px w-6 bg-line" />
      )}

      <div className="flex items-center justify-between gap-2">
        <span className="text-xs uppercase tracking-[0.08em] text-val-muted/70">
          BO{match.bestOf} - M{match.positionInRound}
        </span>
        <Chip tone={tone(match.status)}>{label(match.status)}</Chip>
      </div>

      <div className="mt-2 divide-y divide-line-soft/70 border-t border-line-soft/70">
        <Side
          name={match.teamAName}
          score={scoreA}
          winner={played && match.winnerTeamId === match.teamAId}
          played={played || live}
        />
        <Side
          name={match.teamBName}
          score={scoreB}
          winner={played && match.winnerTeamId === match.teamBId}
          played={played || live}
        />
      </div>

      {match.scheduledAt && (
        <p className="mt-2 border-t border-line-soft/70 pt-2 text-xs uppercase tracking-[0.08em] text-val-muted/70">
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
})

// Set/change/clear one round's time. Shared by the side-by-side column
// header and the single-round header: the single-round view is the
// default past 32 teams, and without the editor there an admin had to
// open the full side-by-side canvas just to set a round time.
function RoundTimeEditor({
  round,
  onSaved,
  tournamentId,
}: {
  round: BracketRound
  onSaved: () => void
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

  if (!isAdmin || roundId === undefined) return null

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
    <div className="mt-2 max-w-xs">
      {editing ? (
        <div className="space-y-1">
          <input
            type="datetime-local"
            value={value}
            onChange={(event) => setValue(event.target.value)}
            className="w-full border border-line bg-ink-deep px-2 py-1 text-xs text-val-white"
          />
          <div className="flex gap-2 text-xs uppercase tracking-[0.08em]">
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
          {error && <p className="text-xs text-val-red">{error}</p>}
        </div>
      ) : (
        <button
          onClick={() => {
            setValue(toLocalInput(round.scheduledAt))
            setEditing(true)
          }}
          className="text-xs uppercase text-val-muted/70 transition-colors hover:text-val-red"
        >
          {round.scheduledAt ? 'Change round time' : 'Set round time'}
        </button>
      )}
    </div>
  )
}

function RoundColumn({
  round,
  onSaved,
  connector,
  tournamentId,
  highlightMatchId,
}: {
  round: BracketRound
  onSaved: () => void
  connector: boolean
  tournamentId: number
  highlightMatchId?: number | null
}) {
  // The connector has to stop at the middle of the first and last card, so it is
  // measured instead of guessed with percentages.
  const cardsRef = useRef<HTMLDivElement | null>(null)
  const [spine, setSpine] = useState<{ top: number; height: number } | null>(null)
  const visibleCount = round.matches.filter((m) => m.status !== 'Bye').length
  const linked = connector && visibleCount > 1
  // A match turning into a bye keeps the round id and match count, so
  // without the status signature the spine kept its old length.
  const matchSignature = round.matches.map((m) => `${m.id}:${m.status}`).join(',')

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
      // offsetTop/offsetHeight are layout pixels, untouched by the viewport's
      // zoom transform; getBoundingClientRect would return scaled values and
      // the spine would drift at any zoom other than 100%.
      const first = cards[0]
      const last = cards[cards.length - 1]
      const top = first.offsetTop + first.offsetHeight / 2
      const bottom = last.offsetTop + last.offsetHeight / 2
      const height = Math.max(0, bottom - top)
      setSpine((prev) =>
        prev && Math.abs(prev.top - top) < 0.5 && Math.abs(prev.height - height) < 0.5
          ? prev
          : { top, height },
      )
    }

    measure()
    // Observe the column box only: its height changes whenever a card
    // does, and observing every card meant 300-511 observers on a big
    // bracket for the same signal.
    const observer = new ResizeObserver(measure)
    observer.observe(box)
    window.addEventListener('resize', measure)
    return () => {
      observer.disconnect()
      window.removeEventListener('resize', measure)
    }
  }, [linked, round.id, matchSignature])

  return (
    <div data-round-column className="flex w-64 shrink-0 flex-col">
      <div className="border-b border-white/10 pb-2.5">
        <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted/70">
          {round.name}
        </p>
        <p className="mt-1 text-xs uppercase tracking-[0.08em] text-val-muted/70">
          BO{round.bestOf}
          {round.scheduledAt ? ` - ${stamp(round.scheduledAt)}` : ''}
        </p>

        <RoundTimeEditor round={round} onSaved={onSaved} tournamentId={tournamentId} />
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
          <MatchCard key={match.id} match={match} connector={linked} highlighted={match.id === highlightMatchId} />
        ))}
      </div>
    </div>
  )
}


type View = { x: number; y: number; k: number }
const MIN_ZOOM = 0.3
const MAX_ZOOM = 1.5
const PAN_MARGIN = 48

// Fixed-height window the whole bracket lives in: drag the background to pan,
// Ctrl+scroll / pinch / buttons to zoom. Cards keep their own clicks, links
// and admin inputs — a pan only starts on empty space.
function BracketViewport({ rounds, focusIndex, children }: {
  rounds: BracketRound[]
  focusIndex: number
  children: React.ReactNode
}) {
  const windowRef = useRef<HTMLDivElement | null>(null)
  const contentRef = useRef<HTMLDivElement | null>(null)
  const [view, setView] = useState<View | null>(null)
  const viewRef = useRef<View>({ x: 0, y: 0, k: 1 })
  const pointers = useRef(new Map<number, { x: number; y: number }>())
  const drag = useRef<{ id: number; startX: number; startY: number; view: View; moved: boolean } | null>(null)
  const pinch = useRef<{ dist: number; mid: { x: number; y: number }; view: View } | null>(null)
  const [grabbing, setGrabbing] = useState(false)

  const clamp = useCallback((v: View): View => {
    const win = windowRef.current
    const content = contentRef.current
    if (!win || !content) return v
    const k = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, v.k))
    const w = content.offsetWidth * k
    const h = content.offsetHeight * k
    const x = w <= win.clientWidth ? (win.clientWidth - w) / 2
      : Math.min(PAN_MARGIN, Math.max(win.clientWidth - w - PAN_MARGIN, v.x))
    const y = h <= win.clientHeight ? (win.clientHeight - h) / 2
      : Math.min(PAN_MARGIN, Math.max(win.clientHeight - h - PAN_MARGIN, v.y))
    return { x, y, k }
  }, [])

  const apply = useCallback((v: View) => {
    const next = clamp(v)
    viewRef.current = next
    setView(next)
  }, [clamp])

  const fit = useCallback(() => {
    const win = windowRef.current
    const content = contentRef.current
    if (!win || !content) return
    const k = Math.min((win.clientWidth - 32) / content.offsetWidth,
      (win.clientHeight - 32) / content.offsetHeight, 1)
    apply({ k, x: (win.clientWidth - content.offsetWidth * k) / 2,
      y: (win.clientHeight - content.offsetHeight * k) / 2 })
  }, [apply])

  // 100%, scrolled so the current round is in view.
  const focusCurrent = useCallback(() => {
    const win = windowRef.current
    const content = contentRef.current
    if (!win || !content) return
    if (content.offsetWidth <= win.clientWidth && content.offsetHeight <= win.clientHeight) {
      apply({ k: 1, x: (win.clientWidth - content.offsetWidth) / 2,
        y: (win.clientHeight - content.offsetHeight) / 2 })
      return
    }
    const column = content.querySelectorAll<HTMLElement>('[data-round-column]')[focusIndex]
    // Centre the column's first card vertically: on a big bracket the
    // current round's cards sit thousands of pixels down (the final of
    // a 512-slot draw is around y=22,400), so pinning y to the top
    // opened on empty space.
    let y = 24
    const card = column?.querySelector<HTMLElement>('[data-bracket-card]')
    if (card) {
      let top = 0
      let node: HTMLElement | null = card
      while (node && node !== content) {
        top += node.offsetTop
        node = node.offsetParent as HTMLElement | null
      }
      y = win.clientHeight / 2 - (top + card.offsetHeight / 2)
    }
    apply({ k: 1, x: column ? 24 - column.offsetLeft : 24, y })
  }, [apply, focusIndex])

  // Open on the current round; refit when the bracket side switches. A
  // refetch hands us a fresh rounds array for the same side, and that must
  // not yank the viewer back from wherever they panned.
  const focusedFor = useRef<string | null>(null)
  const sideKey = rounds.length ? `${rounds[0].isLowerBracket ? 'lower' : 'upper'}:${rounds.length}` : 'empty'
  useLayoutEffect(() => {
    if (focusedFor.current === sideKey) return
    focusedFor.current = sideKey
    focusCurrent()
  }, [focusCurrent, sideKey])

  // Keep the bracket reachable when the window resizes.
  useEffect(() => {
    const win = windowRef.current
    if (!win) return
    const observer = new ResizeObserver(() => apply(viewRef.current))
    observer.observe(win)
    return () => observer.disconnect()
  }, [apply])

  const zoomAround = useCallback((cx: number, cy: number, factor: number) => {
    const v = viewRef.current
    const k = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, v.k * factor))
    const ratio = k / v.k
    apply({ k, x: cx - (cx - v.x) * ratio, y: cy - (cy - v.y) * ratio })
  }, [apply])

  // Wheel inside the window scrolls the bracket; outside it the page
  // scrolls as usual. Once the bracket hits its pan limit in that
  // direction the event is left alone, so the page takes over instead of
  // the scroll dying inside the window. Ctrl+wheel zooms. Needs a
  // non-passive listener to preventDefault.
  useEffect(() => {
    const win = windowRef.current
    if (!win) return
    const onWheel = (event: WheelEvent) => {
      if (event.ctrlKey) {
        event.preventDefault()
        const rect = win.getBoundingClientRect()
        zoomAround(event.clientX - rect.left, event.clientY - rect.top,
          Math.exp(-event.deltaY * 0.002))
        return
      }
      const unit = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? win.clientHeight : 1
      const dx = (event.shiftKey ? event.deltaY : event.deltaX) * unit
      const dy = (event.shiftKey ? 0 : event.deltaY) * unit
      const v = viewRef.current
      const next = clamp({ k: v.k, x: v.x - dx, y: v.y - dy })
      if (next.x === v.x && next.y === v.y) return
      event.preventDefault()
      apply(next)
    }
    win.addEventListener('wheel', onWheel, { passive: false })
    return () => win.removeEventListener('wheel', onWheel)
  }, [apply, clamp, zoomAround])

  const local = (event: React.PointerEvent) => {
    const rect = windowRef.current!.getBoundingClientRect()
    return { x: event.clientX - rect.left, y: event.clientY - rect.top }
  }

  const onPointerDown = (event: React.PointerEvent) => {
    const point = local(event)
    pointers.current.set(event.pointerId, point)
    if (pointers.current.size === 2) {
      const [a, b] = [...pointers.current.values()]
      pinch.current = {
        dist: Math.hypot(a.x - b.x, a.y - b.y),
        mid: { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 },
        view: viewRef.current,
      }
      drag.current = null
      return
    }
    // Pan starts on background only, so card links/inputs/buttons are untouched.
    if ((event.target as HTMLElement).closest('a, button, input, select, textarea, [data-bracket-card]')) return
    drag.current = { id: event.pointerId, startX: point.x, startY: point.y, view: viewRef.current, moved: false }
    windowRef.current?.setPointerCapture(event.pointerId)
    setGrabbing(true)
  }

  const onPointerMove = (event: React.PointerEvent) => {
    if (!pointers.current.has(event.pointerId)) return
    const point = local(event)
    pointers.current.set(event.pointerId, point)
    if (pinch.current && pointers.current.size === 2) {
      const [a, b] = [...pointers.current.values()]
      const dist = Math.hypot(a.x - b.x, a.y - b.y)
      const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 }
      const start = pinch.current
      const k = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, start.view.k * (dist / start.dist)))
      const ratio = k / start.view.k
      apply({ k, x: mid.x - (start.mid.x - start.view.x) * ratio,
        y: mid.y - (start.mid.y - start.view.y) * ratio })
      return
    }
    const d = drag.current
    if (!d || d.id !== event.pointerId) return
    const dx = point.x - d.startX
    const dy = point.y - d.startY
    if (Math.abs(dx) + Math.abs(dy) > 4) d.moved = true
    if (d.moved) apply({ ...d.view, x: d.view.x + dx, y: d.view.y + dy })
  }

  const endPointer = (event: React.PointerEvent) => {
    pointers.current.delete(event.pointerId)
    if (pointers.current.size < 2) pinch.current = null
    if (drag.current?.id === event.pointerId) {
      // A real drag must not turn into a click on release.
      if (drag.current.moved && event.type === 'pointerup') {
        const swallow = (click: MouseEvent) => { click.preventDefault(); click.stopPropagation() }
        window.addEventListener('click', swallow, { capture: true, once: true })
        // If no click follows (release outside), don't eat a later one.
        window.setTimeout(() => window.removeEventListener('click', swallow, true), 350)
      }
      drag.current = null
      setGrabbing(false)
    }
  }

  const zoomStep = (factor: number) => {
    const win = windowRef.current
    if (win) zoomAround(win.clientWidth / 2, win.clientHeight / 2, factor)
  }

  const control =
    'border border-line bg-ink-deep/85 px-2.5 py-1.5 text-xs font-semibold uppercase tracking-[0.08em] text-val-muted backdrop-blur transition-colors hover:border-val-red/60 hover:text-val-white'

  return (
    <div
      ref={windowRef}
      tabIndex={0}
      aria-label="Bracket viewer. Drag to pan, control scroll to zoom."
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={endPointer}
      onPointerCancel={endPointer}
      onPointerLeave={(event) => {
        if (event.buttons === 0) endPointer(event)
      }}
      onBlur={() => {
        pointers.current.clear()
        pinch.current = null
        drag.current = null
        setGrabbing(false)
      }}
      onKeyDown={(event) => {
        // Only when the window itself has focus: arrows typed into a
        // round-time input (or any control inside) belong to that control.
        if (event.target !== event.currentTarget) return
        const step = 64
        const v = viewRef.current
        if (event.key === 'ArrowLeft') apply({ ...v, x: v.x + step })
        else if (event.key === 'ArrowRight') apply({ ...v, x: v.x - step })
        else if (event.key === 'ArrowUp') apply({ ...v, y: v.y + step })
        else if (event.key === 'ArrowDown') apply({ ...v, y: v.y - step })
        else return
        event.preventDefault()
      }}
      className={`relative h-[62svh] max-h-[760px] min-h-[400px] touch-none select-none overflow-hidden [&_input]:select-text [&_textarea]:select-text border border-line bg-ink-deep/40 outline-none focus-visible:border-val-red/60 sm:h-[70vh] ${grabbing ? 'cursor-grabbing' : 'cursor-grab'}`}
    >
      <div
        ref={contentRef}
        className={`absolute left-0 top-0 w-max origin-top-left ${grabbing ? 'will-change-transform' : ''}`}
        style={view ? { transform: `translate(${view.x}px, ${view.y}px) scale(${view.k})` } : { visibility: 'hidden' }}
      >
        {children}
      </div>

      <div className="absolute right-3 top-3 flex items-center gap-1.5">
        <button type="button" aria-label="Zoom out" className={control} onClick={() => zoomStep(1 / 1.25)}>-</button>
        <span className="min-w-12 text-center text-xs font-semibold tabular text-val-muted">
          {Math.round((view?.k ?? 1) * 100)}%
        </span>
        <button type="button" aria-label="Zoom in" className={control} onClick={() => zoomStep(1.25)}>+</button>
        <button type="button" className={control} onClick={fit}>Fit</button>
        <button type="button" className={control} onClick={focusCurrent}>Reset</button>
      </div>

      <p className="pointer-events-none absolute bottom-3 left-3 text-xs uppercase tracking-[0.08em] text-val-muted/60">
        Drag or scroll to pan - Ctrl+scroll to zoom
      </p>
    </div>
  )
}

const PAGE_SIZE = 24

export default function BracketView({
  bracket,
  onSaved,
  myTeamId,
}: {
  bracket: Bracket
  onSaved?: () => void
  myTeamId?: number | null
}) {
  const afterSave = onSaved ?? (() => window.location.reload())
  const hasLower = bracket.hasLowerBracket && bracket.lowerBracket.length > 0
  // Past 32 teams the side-by-side canvas is tens of thousands of
  // pixels tall — beyond GPU texture limits on mobile — so large
  // brackets open one round at a time. The canvas stays one toggle
  // away up to 64 teams; past that it is not offered at all, because
  // a ~40,000px canvas can take a mobile GPU (and the tab) down with
  // it, and everything it offered is in the single-round view now.
  const large = bracket.teamCount > 32
  const allowColumns = bracket.teamCount <= 64

  const [side, setSide] = useState<'upper' | 'lower'>('upper')
  const [roundId, setRoundId] = useState<number | null>(null)
  const [columns, setColumns] = useState(!large)
  // Guard the render too, not just the toggle: a bracket that grows
  // past 64 while this stays mounted must not keep the canvas up.
  const showColumns = columns && allowColumns
  const [query, setQuery] = useState('')
  const [searchOpen, setSearchOpen] = useState(false)
  const searchRef = useRef<HTMLDivElement | null>(null)
  const [page, setPage] = useState(0)
  const [highlightMatchId, setHighlightMatchId] = useState<number | null>(null)
  const gridRef = useRef<HTMLDivElement | null>(null)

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

  const allRounds = side === 'lower' ? bracket.lowerBracket : upperRounds
  // A round where every match resolved as a bye (the usual lower-bracket
  // first round when the upper draw had many byes) contains no match
  // anyone will ever play; its column is pure width. Hide it entirely.
  const visibleRounds = allRounds.filter(
    (r) => r.matches.length === 0 || !r.matches.every((m) => m.status === 'Bye'),
  )
  const rounds = visibleRounds.length > 0 ? visibleRounds : allRounds

  // The round to open on: first with a playable match, else first unfinished,
  // else the last one. One definition for both views — the single-round
  // view's active round and the canvas viewport's focus used to disagree
  // (a finished bracket opened on round 1 in one, the final in the other).
  const focusIndex = Math.max(
    0,
    (() => {
      const ready = rounds.findIndex((r) => r.matches.some((m) => m.status === 'AwaitingResult'))
      if (ready >= 0) return ready
      const open = rounds.findIndex((r) =>
        r.matches.some((m) => m.status !== 'Done' && m.status !== 'Forfeit' && m.status !== 'Bye'))
      return open >= 0 ? open : rounds.length - 1
    })(),
  )
  const active = rounds.find((r) => r.id === roundId) ?? rounds[focusIndex]

  const switchSide = (next: 'upper' | 'lower') => {
    setSide(next)
    setRoundId(null)
    setPage(0)
  }

  // Every match on both sides, tagged with where it lives, for search
  // and jump-to-my-match.
  const located = useMemo(() => {
    const out: { match: Match; side: 'upper' | 'lower'; round: BracketRound }[] = []
    const collect = (list: BracketRound[], which: 'upper' | 'lower') => {
      for (const round of list)
        for (const match of round.matches)
          if (match.status !== 'Bye') out.push({ match, side: which, round })
    }
    collect(upperRounds, 'upper')
    collect(bracket.lowerBracket, 'lower')
    return out
    // upperRounds is rebuilt each render from bracket; key on bracket.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [bracket])

  const jumpTo = useCallback(
    (target: { match: Match; side: 'upper' | 'lower'; round: BracketRound }) => {
      setSide(target.side)
      setColumns(false)
      setRoundId(target.round.id)
      setHighlightMatchId(target.match.id)
      const siblings = target.round.matches.filter((m) => m.status !== 'Bye')
      const index = siblings.findIndex((m) => m.id === target.match.id)
      setPage(index >= 0 ? Math.floor(index / PAGE_SIZE) : 0)
      setQuery('')
      setSearchOpen(false)
      // After the round/page render, bring the card into view.
      window.setTimeout(() => {
        gridRef.current
          ?.querySelector('[data-highlighted="true"]')
          ?.scrollIntoView({ block: 'center', behavior: 'smooth' })
      }, 50)
    },
    [],
  )

  // Keep the total alongside the shown page: silently capping at 8
  // read as "these are all the matches for that name" on a 300-team
  // bracket, where a common substring hits far more.
  const searchResults = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (q.length < 2) return { shown: [], total: 0 }
    const all = located.filter(
      ({ match }) =>
        match.teamAName?.toLowerCase().includes(q) ||
        match.teamBName?.toLowerCase().includes(q),
    )
    return { shown: all.slice(0, 8), total: all.length }
  }, [located, query])
  const searchActive = query.trim().length >= 2
  const searchHidden = searchResults.total - searchResults.shown.length

  const myMatch = useMemo(() => {
    if (!myTeamId) return null
    const mine = located.filter(
      ({ match }) => match.teamAId === myTeamId || match.teamBId === myTeamId,
    )
    // located lists the upper side (Grand Final included) before the
    // lower, so plain order is not match order: a team that came
    // through the Lower Final into the Grand Final has its Lower Final
    // last in the list, and the fallback below used to jump there
    // instead of the Grand Final. Within each tier the Grand Final
    // wins, then the Lower Final (the last lower round).
    const grandFinalId = bracket.grandFinal?.id
    const lowerFinalRoundId = bracket.lowerBracket[bracket.lowerBracket.length - 1]?.id
    const finalRank = (entry: (typeof mine)[number]) =>
      entry.match.id === grandFinalId
        ? 0
        : entry.side === 'lower' && entry.round.id === lowerFinalRoundId
          ? 1
          : 2
    const byFinal = [...mine].sort((a, b) => finalRank(a) - finalRank(b))
    return (
      byFinal.find(({ match }) => match.status === 'AwaitingResult') ??
      byFinal.find(
        ({ match }) => match.status !== 'Done' && match.status !== 'Forfeit',
      ) ??
      mine.find(({ match }) => match.id === grandFinalId) ??
      mine.find((entry) => finalRank(entry) === 1) ??
      mine[mine.length - 1] ??
      null
    )
  }, [located, myTeamId, bracket])

  // The find-team dropdown closes on Escape or a click outside it;
  // typing or refocusing reopens it. It used to stay open over the
  // bracket until a result was picked or the query was cleared.
  useEffect(() => {
    if (!searchOpen) return
    const onPointerDown = (event: PointerEvent) => {
      if (!searchRef.current?.contains(event.target as Node)) setSearchOpen(false)
    }
    // Escape at document level, not just in the input: once focus has
    // moved onto a result button, the input's own key handler no
    // longer sees the key and the dropdown stayed open.
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setSearchOpen(false)
    }
    document.addEventListener('pointerdown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [searchOpen])

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4 border-b border-line pb-4">
        <div className="flex flex-wrap items-center gap-4">
          <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-red">
            {bracket.hasLowerBracket ? 'Double elimination' : 'Single elimination'}
          </p>

          <div className="flex items-center gap-1.5">
            <button
              onClick={() => switchSide('upper')}
              className={[
                'px-3.5 py-2 text-xs font-semibold uppercase tracking-[0.08em] transition-colors',
                side === 'upper' ? 'bg-val-red text-white' : 'text-val-muted hover:text-val-white',
              ].join(' ')}
            >
              Upper bracket
            </button>
            {hasLower && (
              <button
                onClick={() => switchSide('lower')}
                className={[
                  'px-3.5 py-2 text-xs font-semibold uppercase tracking-[0.08em] transition-colors',
                  side === 'lower' ? 'bg-val-red text-white' : 'text-val-muted hover:text-val-white',
                ].join(' ')}
              >
                Lower bracket
              </button>
            )}
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          <div className="relative" ref={searchRef}>
            <input
              value={query}
              onChange={(event) => {
                setQuery(event.target.value)
                setSearchOpen(true)
              }}
              onFocus={() => setSearchOpen(true)}
              onKeyDown={(event) => {
                if (event.key === 'Escape') setSearchOpen(false)
                else if (event.key === 'ArrowDown') setSearchOpen(true)
              }}
              placeholder="Find team"
              aria-label="Find team"
              aria-expanded={searchOpen && searchActive}
              aria-controls="bracket-search-results"
              className="w-44 border border-line bg-ink-deep px-3 py-2 text-xs uppercase tracking-[0.08em] text-val-white placeholder:text-val-muted/60"
            />
            {searchOpen && searchActive && (
              <div id="bracket-search-results" className="absolute left-0 top-full z-20 mt-1 w-72 border border-line bg-ink-deep shadow-xl">
                {searchResults.total === 0 && (
                  <p className="px-3 py-2 text-xs uppercase tracking-[0.08em] text-val-muted">
                    No teams match
                  </p>
                )}
                {searchResults.shown.map(({ match, round, side: matchSide }) => (
                  <button
                    key={match.id}
                    onClick={() => jumpTo({ match, round, side: matchSide })}
                    className="block w-full px-3 py-2 text-left text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:bg-surface-2 hover:text-val-white"
                  >
                    {match.teamAName ?? 'TBD'} vs {match.teamBName ?? 'TBD'}
                    <span className="mt-0.5 block text-val-muted/60">
                      {matchSide === 'lower' ? 'Lower - ' : ''}
                      {round.name}
                    </span>
                  </button>
                ))}
                {searchHidden > 0 && (
                  <p className="border-t border-line-soft px-3 py-2 text-xs uppercase tracking-[0.08em] text-val-muted/70">
                    +{searchHidden} more {searchHidden === 1 ? 'match' : 'matches'} — keep typing to narrow it down
                  </p>
                )}
              </div>
            )}
          </div>
          {myMatch && (
            <button
              onClick={() => jumpTo(myMatch)}
              className="text-xs font-semibold uppercase tracking-[0.08em] text-val-red transition-colors hover:text-val-white"
            >
              Jump to my match
            </button>
          )}
        </div>

        {allowColumns && (
          <button
            onClick={() => setColumns((value) => !value)}
            className="group inline-flex items-center gap-2.5 text-xs font-semibold uppercase text-val-red transition-colors hover:text-val-white"
          >
            {showColumns ? 'One round at a time' : 'All rounds side by side'}
            <span aria-hidden className="transition-transform duration-200 group-hover:translate-x-1">
              &rarr;
            </span>
          </button>
        )}
      </div>

      {showColumns ? (
        <BracketViewport key={side} rounds={rounds} focusIndex={focusIndex}>
          <div className="flex gap-12 p-6">
            {rounds.map((round, index) => (
              <RoundColumn
                key={round.id}
                round={round}
                onSaved={afterSave}
                connector={index < rounds.length - 1}
                tournamentId={bracket.tournamentId}
                highlightMatchId={highlightMatchId}
              />
            ))}
          </div>
        </BracketViewport>
      ) : (
        <>
          <div className="-mx-1 flex gap-2 overflow-x-auto px-1 pb-1">
            {rounds.map((round) => (
              <button
                key={round.id}
                onClick={() => { setRoundId(round.id); setPage(0) }}
                className={[
                  'shrink-0 border px-3 py-2 text-left transition-colors duration-200',
                  active?.id === round.id
                    ? 'border-val-red bg-surface-2 text-val-white'
                    : 'border-line text-val-muted hover:border-val-red/50 hover:text-val-white',
                ].join(' ')}
              >
                <span className="block text-xs font-semibold uppercase tracking-[0.08em]">
                  {round.name}
                </span>
                <span className="mt-1 block text-xs uppercase tracking-[0.08em] text-val-muted/70">
                  {round.matches.filter((m) => m.status !== 'Bye').length}{' '}
                  {round.matches.filter((m) => m.status !== 'Bye').length === 1
                    ? 'match'
                    : 'matches'}{' '}
                  - BO
                  {round.bestOf}
                </span>
              </button>
            ))}
          </div>

          {active && (
            <div>
              <div className="flex items-end justify-between gap-4 border-b border-white/10 pb-2.5">
                <div>
                  <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted/70">
                    {active.name}
                  </p>
                  {/* Keyed by round: switching rounds must not carry an
                      open editor (and its typed value) onto the next
                      round, where Save would write it there. */}
                  <RoundTimeEditor
                    key={active.id}
                    round={active}
                    onSaved={afterSave}
                    tournamentId={bracket.tournamentId}
                  />
                </div>
                {active.scheduledAt && (
                  <p className="text-xs uppercase tracking-[0.08em] text-val-muted/70">
                    {stamp(active.scheduledAt)}
                  </p>
                )}
              </div>
              {(() => {
                const visible = active.matches.filter((match) => match.status !== 'Bye')
                const pageCount = Math.max(1, Math.ceil(visible.length / PAGE_SIZE))
                const safePage = Math.min(page, pageCount - 1)
                const shown = visible.slice(safePage * PAGE_SIZE, (safePage + 1) * PAGE_SIZE)
                return (
                  <>
                    <div ref={gridRef} className="mt-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                      {shown.map((match) => (
                        <div key={match.id} data-highlighted={match.id === highlightMatchId}>
                          <MatchCard
                            match={match}
                            connector={false}
                            highlighted={match.id === highlightMatchId}
                          />
                        </div>
                      ))}
                    </div>
                    {pageCount > 1 && (
                      <div className="mt-4 flex items-center gap-3 text-xs font-semibold uppercase tracking-[0.08em]">
                        <button
                          disabled={safePage === 0}
                          onClick={() => setPage(safePage - 1)}
                          className="border border-line px-3 py-1.5 text-val-muted transition-colors hover:border-val-red/60 hover:text-val-white disabled:opacity-40"
                        >
                          Prev
                        </button>
                        <span className="tabular text-val-muted">
                          Page {safePage + 1} / {pageCount}
                        </span>
                        <button
                          disabled={safePage >= pageCount - 1}
                          onClick={() => setPage(safePage + 1)}
                          className="border border-line px-3 py-1.5 text-val-muted transition-colors hover:border-val-red/60 hover:text-val-white disabled:opacity-40"
                        >
                          Next
                        </button>
                      </div>
                    )}
                  </>
                )
              })()}
            </div>
          )}
        </>
      )}

      <p className="text-xs uppercase text-val-muted/70">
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
