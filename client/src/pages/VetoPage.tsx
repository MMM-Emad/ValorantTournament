import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Button, Chip, Panel, SectionTitle, Skeleton, SkeletonRegion } from '../components/ui'
import { getMatch } from '../api/matches'
import { isNotFound } from '../api/http'
import { errorMessage } from '../lib/api'
import { listTeams } from '../api/teams'
import { actVeto, getVeto, resetVeto, startVeto } from '../api/veto'
import MatchLock from '../components/MatchLock'
import { connectMatchRoom } from '../lib/matchChat'
import type { MatchRoomStatus } from '../lib/matchChat'
import { useSession } from '../lib/session'
import { toast } from '../lib/toast'
import { useAdminScope } from '../lib/adminScope'
import type { Match, Team, Veto } from '../types'

export default function VetoPage() {
  const { id } = useParams()
  const matchId = Number(id)
  const user = useSession()
  const userId = user?.id
  const { canManage } = useAdminScope()

  const [match, setMatch] = useState<Match | null>(null)
  const [veto, setVeto] = useState<Veto | null>(null)
  const [myTeamId, setMyTeamId] = useState<number | null>(null)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [live, setLive] = useState<MatchRoomStatus>('offline')
  const [reconnectNonce, setReconnectNonce] = useState(0)
  const [vetoForbidden, setVetoForbidden] = useState(false)
  const loadSeq = useRef(0)
  // Which team this user captains cannot change mid-veto; resolving it on
  // every load meant a listTeams call per veto step.
  const myTeamFor = useRef<{ key: string; teamId: number | null; at: number } | null>(null)

  const load = useCallback(async (silent = false, prefetched?: Awaited<ReturnType<typeof getMatch>>) => {
    const seq = ++loadSeq.current
    if (!silent) setLoading(true)
    try {
      const result = prefetched ?? (await getMatch(matchId))
      if (seq !== loadSeq.current) return
      setMatch(result.match)

      // Locked and not ours to run: teams/veto/SignalR would only be
      // refused. MatchLock checks silently until it opens.
      if (result.match?.isLocked && !canManage(result.match.tournamentId)) {
        setVeto(null)
        return
      }

      if (result.match && userId) {
        // Keyed by the match's teams and re-resolved after 30s: a
        // captain transfer mid-veto otherwise left the old captain
        // acting (and the new one locked out) until a manual refresh.
        // The hub watcher drops a removed captain within the same
        // window; this keeps the page's own view in step.
        const key = `${result.match.tournamentId}:${userId}:${result.match.teamAId}:${result.match.teamBId}`
        if (
          myTeamFor.current?.key !== key ||
          Date.now() - myTeamFor.current.at > 30_000
        ) {
          const teams = await listTeams(result.match.tournamentId)
          if (seq !== loadSeq.current) return
          const mine = teams.find((t: Team) => t.captainUserId === userId)
          myTeamFor.current = { key, teamId: mine?.id ?? null, at: Date.now() }
        }
        setMyTeamId(myTeamFor.current.teamId)
      }

      try {
        const vetoResult = await getVeto(matchId)
        if (seq !== loadSeq.current) return
        setVeto(vetoResult.veto)
        setVetoForbidden(false)
      } catch (err) {
        if (seq !== loadSeq.current) return
        // 403 is "not your veto", not "no veto yet": keep them apart so
        // the Start button is not offered to people the server refuses.
        // 403/404 are definitive even on a silent refresh — an admin
        // reset deletes the session, and keeping the last step on screen
        // left captains staring at a ghost veto until a manual refresh.
        // Only transient failures keep what is shown.
        const status = (err as { response?: { status?: number } })?.response?.status
        if (status === 403 || isNotFound(err)) {
          setVetoForbidden(status === 403)
          setVeto(null)
        } else if (!silent) {
          setVeto(null)
        }
      }
    } catch (err) {
      // A silent refresh failing must not tear the page (and its live
      // connection) down; only the first load reports not-found/error.
      if (!silent && seq === loadSeq.current) {
        setMatch(null)
        if (!isNotFound(err)) setLoadError(errorMessage(err))
      }
    } finally {
      if (!silent) setLoading(false)
    }
  }, [matchId, userId, canManage])

  useEffect(() => {
    void load()
  }, [load])

  // MatchLock's silent check: refetch the match only while it stays
  // locked; once open, a full silent load pulls teams and veto in.
  const checkUnlock = useCallback(async () => {
    try {
      const result = await getMatch(matchId)
      setMatch(result.match)
      if (result.match && (!result.match.isLocked || canManage(result.match.tournamentId)))
        void load(true, result)
    } catch {
      // Best effort; MatchLock re-arms and checks again.
    }
  }, [matchId, canManage, load])

  // Live veto: the other captain's pick lands here without a refresh. Only
  // opened once the match is loaded and this user is actually in the room —
  // a captain of one of the two teams, or an admin who runs it. Connecting
  // first and being refused left the page claiming to connect forever.
  const inRoom =
    match !== null &&
    !(match.isLocked && !canManage(match.tournamentId)) &&
    (canManage(match.tournamentId) ||
      (myTeamId !== null && (myTeamId === match.teamAId || myTeamId === match.teamBId)))

  useEffect(() => {
    if (!userId || !inRoom) return

    let connection: { stop: () => Promise<void> } | null = null
    let cancelled = false

    const open = async () => {
      try {
        const hub = await connectMatchRoom(matchId, { onVetoChanged: () => void load(true), onMatchChanged: () => void load(true), onStatus: setLive, onRejoined: () => void load(true) })
        if (cancelled) {
          await hub.stop()
          return
        }
        connection = hub
      } catch {
        // Live updates are a bonus; the page still works with a manual refresh.
      }
    }

    void open()

    return () => {
      cancelled = true
      void connection?.stop()
    }
  }, [matchId, userId, load, inRoom, reconnectNonce])

  async function start() {
    setBusy(true)
    try {
      await startVeto(matchId)
      toast.success('Veto started.')
      await load(true)
    } catch (e) {
      toast.error(e instanceof Error ? errorMessage(e) : 'Could not start the veto.')
    } finally {
      setBusy(false)
    }
  }

  async function reset() {
    if (!window.confirm('Reset the veto? Every pick and side is cleared and the maps go back to the pool.')) return
    setBusy(true)
    try {
      await resetVeto(matchId)
      toast.success('Veto reset.')
      await load(true)
    } catch (e) {
      toast.error(e instanceof Error ? errorMessage(e) : 'Could not reset the veto.')
    } finally {
      setBusy(false)
    }
  }

  async function act(mapId: number, side?: 'Attack' | 'Defense', label?: string) {
    if (!veto) return
    // A ban/pick cannot be taken back; one misclick used to decide it.
    const verb =
      veto.currentStepAction === 'Ban'
        ? 'Ban'
        : veto.currentStepAction === 'SidePick'
          ? 'Choose'
          : 'Pick'
    if (!window.confirm(`${verb} ${label ?? side ?? 'this map'}? This cannot be undone.`))
      return
    setBusy(true)
    try {
      await actVeto(matchId, veto.currentStepNumber, mapId, side)
      await load(true)
    } catch (e) {
      toast.error(e instanceof Error ? errorMessage(e) : 'That action was refused.')
      void load(true)
    } finally {
      setBusy(false)
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-12">
        <SkeletonRegion label="Loading veto">
          <Skeleton className="h-3 w-32" />
          <div className="mt-6 flex items-center gap-3">
            <Skeleton className="cut-tr h-6 w-16" />
            <Skeleton className="h-3 w-32" />
          </div>
          <Skeleton className="mt-4 h-11 w-2/3 md:h-12" />
          <Skeleton className="mt-10 h-8 w-56" />
          <div className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {Array.from({ length: 7 }, (_, i) => (
              <Skeleton key={i} className="cut-tl-br h-28 border border-line" />
            ))}
          </div>
        </SkeletonRegion>
      </div>
    )
  }

  if (!match) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-20">
        <h1 className="text-4xl">{loadError ? 'Could not load the match' : 'Match not found'}</h1>
        {loadError && <p className="mt-3 text-val-muted">{loadError}</p>}
      </div>
    )
  }

  const isAdmin = canManage(match.tournamentId)

  if (match.isLocked && !isAdmin) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-12">
        <Link
          to={`/matches/${match.id}`}
          className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
        >
          <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
          Back to the match
        </Link>

        <div className="mt-6 flex flex-wrap items-center gap-3">
          <Chip tone="soon">Veto</Chip>
          <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
            {match.roundName} - BO{match.bestOf}
          </span>
        </div>

        <h1 className="mt-4 text-4xl md:text-5xl">
          {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
        </h1>

        <MatchLock scheduledAt={match.scheduledAt} onCheckUnlock={() => void checkUnlock()} />
      </div>
    )
  }

  const running = veto?.state === 'InProgress'
  const myTurn = Boolean(running && myTeamId && veto?.currentStepTeamId === myTeamId)
  const canAct = Boolean(running && (myTurn || isAdmin))

  // A side step has no map of its own: it belongs to the map picked just before it.
  const sideMapName =
    veto?.steps[veto.currentStepNumber - 1]?.mapName ??
    veto?.steps[veto.currentStepNumber - 2]?.mapName ??
    null

  return (
    <div className="mx-auto max-w-5xl px-5 py-12">
      <Link
        to={`/matches/${match.id}`}
        className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
      >
        <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
        Back to the match
      </Link>

      <div className="mt-6 flex flex-wrap items-center gap-3">
        <Chip tone="live">Veto</Chip>
        <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
          {match.roundName} - BO{match.bestOf}
        </span>
      </div>

      <h1 className="mt-4 text-4xl md:text-5xl">
        {match.teamAName ?? 'TBD'} <span className="text-val-muted">vs</span> {match.teamBName ?? 'TBD'}
      </h1>

      {inRoom && live !== 'live' && (
        <p className="mt-3 flex items-center gap-3 text-xs uppercase tracking-[0.08em] text-val-muted">
          {live === 'offline' ? (
            <>
              Live updates are off.
              <button
                onClick={() => setReconnectNonce((n) => n + 1)}
                className="cursor-pointer text-val-red transition-colors hover:text-val-white"
              >
                Reconnect
              </button>
            </>
          ) : (
            'Connecting live updates...'
          )}
        </p>
      )}

      {veto && isAdmin && (
        <div className="mt-4 flex flex-wrap items-center gap-3">
          <button
            disabled={busy}
            onClick={() => void reset()}
            className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red disabled:opacity-50"
          >
            Reset veto
          </button>
        </div>
      )}

      {!veto && vetoForbidden && (
        <Panel className="mt-8 p-6">
          <p className="text-sm text-val-muted">
            Only the two captains and the admin can see and run this veto.
          </p>
        </Panel>
      )}

      {!veto && !vetoForbidden && match.status !== 'Done' && match.status !== 'Forfeit' && match.status !== 'Bye' && (
        <Panel className="mt-8 p-6">
          <p className="text-sm text-val-muted">
            The veto needs exactly seven active maps. Both captains can start it, or the admin can.
          </p>
          <div className="mt-4">
            <Button disabled={busy} onClick={start}>
              Start veto
            </Button>
          </div>
        </Panel>
      )}

      {veto &&
        (veto.state === 'Pending' || veto.state === 'Cancelled') &&
        match.status !== 'Done' &&
        match.status !== 'Forfeit' &&
        match.status !== 'Bye' && (
        <Panel className="mt-8 p-6">
          <p className="text-sm text-val-muted">
            {veto.state === 'Cancelled'
              ? 'This veto was cancelled. Starting again replaces it with a fresh one.'
              : 'This veto has not started yet.'}
          </p>
          <div className="mt-4">
            <Button disabled={busy} onClick={start}>
              Start veto
            </Button>
          </div>
        </Panel>
      )}

      {veto && running && (
        <Panel className="mt-8 p-6">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <div>
              <p className="text-xs uppercase tracking-[0.08em] text-val-muted">
                Step {veto.currentStepNumber} of {veto.totalSteps}
              </p>
              <p className="mt-2 font-display text-2xl">
                {veto.steps[veto.currentStepNumber - 1]?.teamName}{' '}
                <span className="text-val-red">
                  {veto.currentStepAction === 'Ban'
                    ? 'bans a map'
                    : veto.currentStepAction === 'SidePick'
                      ? 'chooses a side'
                      : 'picks a map'}
                </span>
              </p>
            </div>
            <Chip tone={myTurn ? 'live' : 'done'}>
              {myTurn ? 'Your turn' : isAdmin ? 'Admin override' : 'Waiting'}
            </Chip>
          </div>
        </Panel>
      )}

      {veto && (running || veto.state === 'Completed') && (
        <div className="mt-8">
          <SectionTitle
            label={running ? (veto.currentStepAction === 'SidePick' ? 'Side' : 'Map pool') : 'Final maps'}
            title={
              running
                ? veto.currentStepAction === 'SidePick'
                  ? `Choose the side for ${sideMapName ?? 'this map'}`
                  : 'Click a map to act'
                : 'In play order'
            }
          />

          {running && veto.currentStepAction === 'SidePick' ? (
            <div className="mt-4 grid gap-3 sm:grid-cols-2">
              {(['Attack', 'Defense'] as const).map((side) => (
                <button
                  key={side}
                  disabled={!canAct || busy}
                  onClick={() => act(0, side, side)}
                  className={[
                    'panel-flat cut-tl-br h-24 border border-line text-xl font-semibold uppercase tracking-[0.08em] transition-all duration-200',
                    canAct ? 'hover:-translate-y-0.5 hover:border-val-red hover:shadow-[0_14px_32px_rgba(255,70,85,0.18)]' : 'cursor-not-allowed opacity-60',
                  ].join(' ')}
                >
                  {side}
                </button>
              ))}
            </div>
          ) : running ? (
            <div className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
              {veto.availableMaps.map((map) => (
                <button
                  key={map.id}
                  disabled={!canAct || busy}
                  onClick={() => act(map.id, undefined, map.name)}
                  className={[
                    'panel-flat cut-tl-br group relative h-28 overflow-hidden border border-line text-left transition-all duration-200',
                    canAct
                      ? 'hover:-translate-y-0.5 hover:border-val-red hover:shadow-[0_14px_32px_rgba(255,70,85,0.18)]'
                      : 'cursor-not-allowed opacity-60',
                  ].join(' ')}
                >
                  {map.imageUrl && (
                    <img
                      src={map.imageUrl}
                      alt=""
                      className="absolute inset-0 h-full w-full scale-[1.02] object-cover opacity-45 transition-all duration-300 will-change-transform group-hover:scale-105 group-hover:opacity-65"
                    />
                  )}
                  <div className="absolute inset-0 bg-gradient-to-t from-ink via-ink/60 to-transparent" />
                  <div className="relative flex h-full flex-col justify-end p-4">
                    <div className="flex items-end justify-between gap-2">
                      <span className="text-lg font-semibold leading-none">{map.name}</span>
                      <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                        {veto.currentStepAction === 'Ban' ? 'Ban' : 'Pick'}
                      </span>
                    </div>
                  </div>
                </button>
              ))}
            </div>
          ) : (
            <div className="mt-4 space-y-2">
              {veto.maps.map((map) => (
                <Panel key={map.mapNumber} className="flex items-center justify-between px-4 py-3">
                  <div className="flex items-center gap-3">
                    <span className="text-lg text-val-muted tabular">M{map.mapNumber}</span>
                    <span className="text-sm">{map.mapName}</span>
                  </div>
                  <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                    {map.pickedSide
                      ? `${map.pickedSide} - ${
                          map.sidePickedByTeamId === match.teamAId
                            ? match.teamAName
                            : map.sidePickedByTeamId === match.teamBId
                              ? match.teamBName
                              : 'picked'
                        }`
                      : map.sidePickedByTeamId === match.teamAId
                        ? `${match.teamAName} picks side`
                        : map.sidePickedByTeamId === match.teamBId
                          ? `${match.teamBName} picks side`
                          : 'Side to be picked'}
                  </span>
                </Panel>
              ))}
            </div>
          )}
        </div>
      )}

      {veto && (
        <div className="mt-10">
          <SectionTitle label="History" title="Every step" />
          <div className="mt-4 space-y-1.5">
            {veto.steps.map((step) => (
              <div
                key={step.stepNumber}
                className={[
                  'flex items-center justify-between border-l-2 px-4 py-2 text-sm',
                  step.actedAt ? 'border-line text-val-white/80' : 'border-val-red/50 text-val-muted',
                ].join(' ')}
              >
                <div className="flex items-center gap-3">
                  <span className="text-xs text-val-muted tabular">
                    {String(step.stepNumber).padStart(2, '0')}
                  </span>
                  <span>{step.teamName}</span>
                  <span
                    className={step.action === 'Ban' ? 'text-val-red/80' : 'text-val-white/60'}
                  >
                    {step.action}
                  </span>
                  {step.actedByAdmin && (
                    <span className="text-xs uppercase tracking-[0.08em] text-val-muted">admin</span>
                  )}
                </div>
                <span className={step.mapName || step.side ? 'text-val-white' : 'text-val-muted/60'}>
                  {step.action === 'SidePick' ? step.side ?? 'waiting' : step.mapName ?? 'waiting'}
                </span>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  )
}
