import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { Button, Chip, Field, Panel, PanelSkeleton, SectionTitle, Skeleton, SkeletonRegion, matchStatusLabel } from '../components/ui'
import MatchLock from '../components/MatchLock'
import {
  getMatch,
  enterMapResult,
  forfeitMatch,
  removeLastMapResult,
  revertResult,
  setMatchTime,
} from '../api/matches'
import { isNotFound } from '../api/http'
import { errorMessage } from '../lib/api'
import { API_URL } from '../lib/api'
import { connectMatchRoom } from '../lib/matchChat'
import type { MatchRoomStatus } from '../lib/matchChat'
import { getChat, sendChat } from '../api/chat'
import { getVeto, startVeto } from '../api/veto'
import { useSession } from '../lib/session'
import { Countdown } from '../components/Countdown'
import { toast } from '../lib/toast'
import { imageSizeError } from '../lib/imageUpload'
import { useAdminScope } from '../lib/adminScope'
import type { ChatChannel, ChatMessage, Match, Veto } from '../types'

// A real Valorant map score: 13 with the loser on 11 or fewer, or overtime
// won by two after 12-12. Checked here so a typo is caught before sending.
const validMapScore = (a: number, b: number) => {
  const hi = Math.max(a, b)
  const lo = Math.min(a, b)
  return (hi === 13 && lo <= 11) || (lo >= 12 && hi - lo === 2)
}

const statusTone = (status: Match['status']) =>
  status === 'AwaitingResult' ? 'live' : status === 'Done' || status === 'Forfeit' ? 'soon' : 'done'

// Cloudinary returns a full URL; a locally stored screenshot comes back as /uploads/...
const imageSrc = (url: string) => (/^https?:\/\//i.test(url) ? url : `${API_URL}${url}`)

const toLocalInput = (value: string | null) => {
  if (!value) return ''
  const d = new Date(value)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export default function MatchPage() {
  const { id } = useParams()
  const matchId = Number(id)

  const [match, setMatch] = useState<Match | null>(null)
  const [veto, setVeto] = useState<Veto | null>(null)
  const [loading, setLoading] = useState(true)

  const [mapScores, setMapScores] = useState<Record<number, { a: string; b: string }>>({})
  // Messages per room: 'shared' plus one entry per private admin chat,
  // keyed by team id. Null until the shared room loads (or is refused).
  const [chats, setChats] = useState<Record<string, ChatMessage[]> | null>(null)
  // Whether an older page exists per room, from the server's hasMore.
  const [chatHasMore, setChatHasMore] = useState<Record<string, boolean>>({})
  const [loadingOlder, setLoadingOlder] = useState(false)
  const [channels, setChannels] = useState<ChatChannel[]>([])
  const [activeChat, setActiveChat] = useState<string>('shared')
  const [unread, setUnread] = useState<string[]>([])
  const activeChatRef = useRef('shared')
  // Drafts are per channel: a private admin message typed, then a tab
  // switch to the shared room and Enter, used to publish it to the
  // opponent. Each room keeps its own text and attachment.
  const [chatDrafts, setChatDrafts] = useState<Record<string, string>>({})
  const [chatFiles, setChatFiles] = useState<Record<string, File | null>>({})
  const chatBody = chatDrafts[activeChat] ?? ''
  const chatFile = chatFiles[activeChat] ?? null
  const setChatBody = (value: string) =>
    setChatDrafts((prev) => ({ ...prev, [activeChat]: value }))
  const setChatFile = (file: File | null) =>
    setChatFiles((prev) => ({ ...prev, [activeChat]: file }))
  const [chatBusy, setChatBusy] = useState(false)
  const [roomStatus, setRoomStatus] = useState<MatchRoomStatus>('connecting')
  const [reconnectNonce, setReconnectNonce] = useState(0)
  const chatEnd = useRef<HTMLDivElement | null>(null)
  const [time, setTime] = useState('')
  const [busy, setBusy] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [vetoForbidden, setVetoForbidden] = useState(false)
  const chatBox = useRef<HTMLDivElement | null>(null)
  const chatNearBottom = useRef(true)
  // Route switches keep this component mounted: a slow load/refresh for
  // the previous match must not land on the new one. loadSeq orders
  // overlapping loads; matchIdRef lets the silent paths (which must not
  // supersede a load and strand the skeleton) check they are still
  // talking about the match on screen.
  const loadSeq = useRef(0)
  const matchIdRef = useRef(matchId)
  useEffect(() => {
    matchIdRef.current = matchId
  }, [matchId])

  const setMapScore = (mapNumber: number, side: 'a' | 'b', value: string) =>
    setMapScores((prev) => ({
      ...prev,
      [mapNumber]: { a: prev[mapNumber]?.a ?? '', b: prev[mapNumber]?.b ?? '', [side]: value },
    }))

  const { canManage } = useAdminScope()
  const queryClient = useQueryClient()
  const user = useSession()
  const signedIn = Boolean(user)
  const userId = user?.id

  // The match room (veto + chat) is the two captains' and the admins'
  // only; the API refuses everyone else with a 403. The single-match
  // read carries both captain ids, so a spectator is known before
  // firing getVeto/getChat at all — no pair of doomed 403s per visit.
  // A tournament admin whose scope has not loaded yet reads as a
  // spectator here; canManage changes identity when it lands, which
  // reruns load and the chat effect and opens the room then.
  const inRoomFor = useCallback(
    (m: Match | null | undefined) =>
      Boolean(
        m &&
          userId &&
          (canManage(m.tournamentId) ||
            m.teamACaptainUserId === userId ||
            m.teamBCaptainUserId === userId),
      ),
    [canManage, userId],
  )

  const load = useCallback(async () => {
    const seq = ++loadSeq.current
    setLoading(true)
    // The previous match's error/veto must not describe this one: a 404
    // here would otherwise show the old failure, and a locked or
    // signed-out view never refetches the veto to replace the stale one.
    setLoadError('')
    setVeto(null)
    setVetoForbidden(false)
    try {
      const result = await getMatch(matchId)
      if (seq !== loadSeq.current) return
      setMatch(result.match)
      setTime(toLocalInput(result.match?.ownScheduledAt ?? null))
      // A locked room the viewer does not run answers veto/chat with
      // refusals; do not fire those requests until it opens. A
      // spectator (not a captain, not an admin here) is refused the
      // same way, so the veto is not requested for them either; the
      // forbidden flag just hides the Start button, as the 403 did.
      const lockedForViewer =
        result.match?.isLocked && !canManage(result.match.tournamentId)
      if (!lockedForViewer && inRoomFor(result.match)) {
        try {
          const vetoResult = await getVeto(matchId)
          if (seq !== loadSeq.current) return
          setVeto(vetoResult.veto)
          setVetoForbidden(false)
        } catch (err) {
          if (seq !== loadSeq.current) return
          const status = (err as { response?: { status?: number } })?.response?.status
          setVetoForbidden(status === 403)
          setVeto(null)
        }
      } else if (signedIn && !lockedForViewer) {
        setVetoForbidden(true)
      }
    } catch (err) {
      if (seq !== loadSeq.current) return
      setMatch(null)
      if (!isNotFound(err)) setLoadError(errorMessage(err))
    } finally {
      // A superseded load finishing late must not drop the skeleton
      // while its replacement is still in flight.
      if (seq === loadSeq.current) setLoading(false)
    }
  }, [matchId, signedIn, canManage, inRoomFor])

  useEffect(() => {
    void load()
  }, [load])

  // Silent counterpart to load: no skeleton, and a failed refetch
  // keeps the match already on screen instead of replacing the page
  // with an error. Returns the match it landed (undefined when the
  // refetch failed or the route moved on) so run() below can sync
  // the match-time input; the live-update callers ignore it, which
  // also keeps a push from clobbering a time being typed.
  const refresh = useCallback(async (prefetched?: Awaited<ReturnType<typeof getMatch>>) => {
    // A refresh still in flight when the route switches to another
    // match belongs to the old one; landing it would overwrite the new
    // match (or pair its veto with the old match's data).
    if (matchId !== matchIdRef.current) return
    try {
      const result = prefetched ?? (await getMatch(matchId))
      if (matchId !== matchIdRef.current) return
      setMatch(result.match)
      if (result.match?.isLocked && !canManage(result.match.tournamentId))
        return result.match
      // Captaincy moved away (or this was always a spectator): the veto
      // is no longer ours to request, and a summary from when it was
      // must not stay on screen.
      if (!inRoomFor(result.match)) {
        setVeto(null)
        setVetoForbidden(true)
        return result.match
      }
      try {
        const vetoResult = await getVeto(matchId)
        if (matchId !== matchIdRef.current) return
        setVeto(vetoResult.veto)
        setVetoForbidden(false)
      } catch (err) {
        // Definitive answers clear the summary even on this silent
        // refresh: after an admin reset the veto is gone (404), and a
        // 403 means it is no longer ours to see. Transient failures
        // keep the last summary instead of flickering it away.
        if (matchId !== matchIdRef.current) return
        const status = (err as { response?: { status?: number } })?.response?.status
        if (status === 403 || isNotFound(err)) {
          setVetoForbidden(status === 403)
          setVeto(null)
        }
      }
      return result.match
    } catch {
      // A live refresh is best effort; the page keeps what it already shows.
    }
  }, [matchId, canManage, inRoomFor])

  // MatchLock's silent check: refetch the match only. Once it opens (or
  // the viewer turns out to run it), the full refresh pulls the veto in
  // and the chat effect below unblocks on the lock flip.
  const checkUnlock = useCallback(async () => {
    try {
      const result = await getMatch(matchId)
      if (matchId !== matchIdRef.current) return
      setMatch(result.match)
      if (result.match && (!result.match.isLocked || canManage(result.match.tournamentId)))
        void refresh(result)
    } catch {
      // Best effort; MatchLock re-arms and checks again.
    }
  }, [matchId, canManage, refresh])

  const addMessage = useCallback(
    (message: ChatMessage) => {
      const key = message.teamId ? String(message.teamId) : 'shared'
      setChats((prev) => {
        if (!prev) return prev
        const room = prev[key] ?? []
        if (room.some((m) => m.id === message.id)) return prev
        return { ...prev, [key]: [...room, message] }
      })
      // A live arrival in a room nobody is looking at earns its tab a
      // dot; your own message never does.
      if (key !== activeChatRef.current && message.senderUserId !== userId)
        setUnread((prev) => (prev.includes(key) ? prev : [...prev, key]))
    },
    [userId],
  )

  const mergeMessages = useCallback((key: string, messages: ChatMessage[]) => {
    setChats((prev) => {
      if (!prev) return { [key]: messages }
      const known = new Set((prev[key] ?? []).map((m) => m.id))
      return {
        ...prev,
        [key]: [...(prev[key] ?? []), ...messages.filter((m) => !known.has(m.id))].sort(
          (a, b) => a.id - b.id,
        ),
      }
    })
  }, [])

  // Page backwards from the oldest message held in the open room. The
  // scroll position is kept where the reader was: prepending a page
  // would otherwise shove the conversation down by its height.
  const loadOlderChat = async () => {
    if (!match || loadingOlder) return
    const channel = activeChat
    const oldest = (chats?.[channel] ?? [])[0]
    if (!oldest) return
    // Capture the exact room scope (match + account) this page belongs
    // to. A prefix check on the match id let an account switch on the
    // same match merge the previous account's page into the new room.
    const scopeAtStart = chatScopeRef.current
    const box = chatBox.current
    const prevHeight = box?.scrollHeight ?? 0
    const prevTop = box?.scrollTop ?? 0
    chatNearBottom.current = false
    setLoadingOlder(true)
    try {
      const teamId = channel === 'shared' ? null : Number(channel)
      const result = await getChat(match.id, teamId, oldest.id)
      // Navigated to another match (or account) while loading: the
      // page belongs to the old room, not whatever is open now.
      if (chatScopeRef.current !== scopeAtStart) return
      mergeMessages(channel, result.messages)
      setChatHasMore((prev) => ({ ...prev, [channel]: result.hasMore }))
      requestAnimationFrame(() => {
        if (chatScopeRef.current !== scopeAtStart) return
        if (chatBox.current)
          chatBox.current.scrollTop =
            prevTop + (chatBox.current.scrollHeight - prevHeight)
      })
    } catch (e) {
      if (chatScopeRef.current === scopeAtStart)
        toast.error(e instanceof Error ? errorMessage(e) : 'Could not load older messages.')
    } finally {
      // The chat effect resets the flag when the scope changes; an old
      // load finishing late must not clear a new room's in-flight load.
      if (chatScopeRef.current === scopeAtStart) setLoadingOlder(false)
    }
  }

  const openChatTab = (key: string) => {
    activeChatRef.current = key
    setActiveChat(key)
    setUnread((prev) => prev.filter((k) => k !== key))
    chatNearBottom.current = true
  }

  // Keyed by the match id, not the match object: every refresh replaces the
  // object, and depending on it tore the chat connection down and refetched
  // the whole history each time.
  const loadedMatchId = match?.id ?? null
  const lockedForViewer = Boolean(
    match?.isLocked && !canManage(match.tournamentId),
  )
  // In the room for the match actually on screen (not the previous one
  // still in state during a route switch) and not locked out of it.
  const inRoom = match?.id === matchId && !lockedForViewer && inRoomFor(match)

  const chatScopeRef = useRef('')
  const teamKey = `${match?.teamAId ?? ''}:${match?.teamBId ?? ''}`

  useEffect(() => {
    // Navigating match -> match keeps this component mounted with the
    // old match still in state until the new one loads. Until they agree,
    // show no chat at all: merging would carry the previous match's
    // private rooms into the new match's tabs.
    // Spectators never open the room: getChat would only answer 403.
    // inRoom flips true when the admin scope lands or captaincy moves
    // to this viewer, and the effect reruns then.
    if (!loadedMatchId || !userId || loadedMatchId !== matchId || lockedForViewer || !inRoom) {
      // Leaving the room (locked, captaincy/admin moved, signed out, route
      // switch) must forget the scope: keeping it made the in-flight
      // loadOlder/submitChat guards still match the room just left, and
      // re-entering the same match+account skipped the draft/channel
      // reset below because the scope looked unchanged.
      chatScopeRef.current = ''
      setChats(null)
      setChannels([])
      setUnread([])
      setLoadingOlder(false)
      return
    }

    // A new match or account starts from the shared tab with no dots;
    // a manual reconnect of the same room keeps what is on screen.
    const scope = `${loadedMatchId}:${userId}`
    if (chatScopeRef.current !== scope) {
      chatScopeRef.current = scope
      activeChatRef.current = 'shared'
      setActiveChat('shared')
      setUnread([])
      setChannels([])
      setChats(null)
      setChatHasMore({})
      setChatDrafts({})
      setChatFiles({})
      setLoadingOlder(false)
    }

    let connection: { stop: () => Promise<void> } | null = null
    let cancelled = false

    const open = async () => {
      try {
        const shared = await getChat(loadedMatchId)
        if (cancelled) return
        setChats((prev) => ({ ...(prev ?? {}), shared: shared.messages }))
        setChatHasMore((prev) => ({ ...prev, shared: shared.hasMore }))
        setChannels(shared.channels)
        // A team reverted out of the match takes its private tab with it;
        // if that tab was open, fall back to the shared room instead of
        // showing a room that no longer exists here.
        if (
          activeChatRef.current !== 'shared' &&
          !shared.channels.some((channel) => String(channel.teamId) === activeChatRef.current)
        ) {
          activeChatRef.current = 'shared'
          setActiveChat('shared')
        }

        // Private rooms load alongside; one failing (captaincy moved
        // since the list was made) must not take the shared room down.
        await Promise.all(
          shared.channels.map((channel) =>
            getChat(loadedMatchId, channel.teamId)
              .then((result) => {
                if (!cancelled) {
                  setChats((prev) => ({ ...(prev ?? {}), [channel.teamId]: result.messages }))
                  setChatHasMore((prev) => ({ ...prev, [channel.teamId]: result.hasMore }))
                }
              })
              .catch(() => undefined),
          ),
        )
        if (cancelled) return

        try {
          const hub = await connectMatchRoom(
            loadedMatchId,
            {
              onMessage: addMessage,
              onStatus: setRoomStatus,
              // The veto finishing creates the maps, so the page refetches when it moves.
              onVetoChanged: () => void refresh(),
              onMatchChanged: () => void refresh(),
              // Anything posted during a disconnect gap is refetched and merged.
              onRejoined: () => {
                // A rejoin landing after this effect was cleaned up
                // (match/account/team switch) belongs to the old room:
                // merging its pages would carry that room's messages
                // into whatever is open now.
                if (cancelled) return
                void refresh()
                void getChat(loadedMatchId)
                  .then((result) => {
                    if (!cancelled) mergeMessages('shared', result.messages)
                  })
                  .catch(() => undefined)
                for (const channel of shared.channels)
                  void getChat(loadedMatchId, channel.teamId)
                    .then((result) => {
                      if (!cancelled) mergeMessages(String(channel.teamId), result.messages)
                    })
                    .catch(() => undefined)
              },
            },
            shared.channels.map((channel) => channel.teamId),
          )
          if (cancelled) {
            await hub.stop()
            return
          }
          connection = hub
        } catch {
          // Live updates are a bonus; the messages still load and send without them.
        }
      } catch {
        if (!cancelled) setChats(null)
      }
    }

    void open()

    return () => {
      cancelled = true
      void connection?.stop()
    }
    // teamKey: a team arriving into a TBD slot (or swapped by a revert)
    // changes which private channels exist and which SignalR groups to
    // join. Depending on the ids reruns this effect — refetch channels,
    // rejoin groups — instead of missing the new captain's private
    // messages until a manual refresh. The string is stable across
    // ordinary refreshes, so this cannot loop.
  }, [loadedMatchId, matchId, userId, addMessage, mergeMessages, refresh, reconnectNonce, teamKey, lockedForViewer, inRoom])

  useEffect(() => {
    // Scroll inside the chat box only, and only when the reader is already
    // near the bottom: a new message must not yank the whole page down.
    const box = chatBox.current
    if (box && chatNearBottom.current) box.scrollTop = box.scrollHeight
  }, [chats, activeChat])

  const submitChat = async () => {
    if (!match || chatBusy) return
    if (!chatBody.trim() && !chatFile) return

    // Capture the channel: switching tabs while the send is in flight
    // must clear the room sent from, not the one now open. Capture the
    // room scope too (match + account, like loadOlderChat): a send
    // landing after a match/account switch must not insert the old
    // room's message — private ones included — into the new room, nor
    // clear a draft typed there under the same channel key.
    const channel = activeChat
    const scopeAtStart = chatScopeRef.current
    const sentMatchId = match.id
    setChatBusy(true)
    try {
      const teamId = channel === 'shared' ? null : Number(channel)
      const sent = await sendChat(sentMatchId, chatBody, chatFile, teamId)
      if (chatScopeRef.current !== scopeAtStart) return
      addMessage(sent)
      setChatDrafts((prev) => ({ ...prev, [channel]: '' }))
      setChatFiles((prev) => ({ ...prev, [channel]: null }))
    } catch (e) {
      if (chatScopeRef.current === scopeAtStart)
        toast.error(e instanceof Error ? errorMessage(e) : 'Could not send that.')
    } finally {
      // Always clear: busy stayed true across the scope switch (that is
      // what stopped a second send starting), so guarding this too
      // would leave the new room's Send disabled for good.
      setChatBusy(false)
    }
  }

  async function run(action: () => Promise<unknown>, done: string) {
    const tournamentId = match?.tournamentId
    setBusy(true)
    try {
      await action()
      toast.success(done)
      // This page fetches outside React Query, but the tournament page
      // and home/tournaments lists cache what a result, forfeit, time
      // or veto start just changed (bracket scores/advancement, the
      // tournament's status/champion, the list's status). Mark those
      // prefixes stale so going back refetches instead of showing the
      // pre-action copy for the rest of the staleTime.
      await Promise.all([
        queryClient.invalidateQueries({
          // ['bracket', undefined] would prefix-match nothing.
          queryKey: tournamentId === undefined ? ['bracket'] : ['bracket', tournamentId],
        }),
        queryClient.invalidateQueries({ queryKey: ['tournament'] }),
        queryClient.invalidateQueries({ queryKey: ['tournaments', 'all'] }),
      ])
      // Draft scores belong to the state before the action; after an
      // entry or a revert they would pre-fill the wrong map.
      setMapScores({})
      // refresh, not load: the page is already showing this match, so
      // a post-action refetch must not flash the full-page skeleton
      // (unmounting the chat and losing scroll/focus) or replace a
      // successful action's page with an error if the refetch blips.
      // The one thing load also did was sync the match-time input;
      // do that from the landed match so clearing an override does
      // not leave the old time sitting in the field, ready to be
      // saved straight back. Guarded like refresh itself: a route
      // switch mid-action must not stamp this match's time onto the
      // next match's page.
      const updated = await refresh()
      if (updated && matchId === matchIdRef.current)
        setTime(toLocalInput(updated.ownScheduledAt))
    } catch (e) {
      toast.error(e instanceof Error ? errorMessage(e) : 'Something went wrong.')
    } finally {
      setBusy(false)
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-4xl px-5 py-12">
        <SkeletonRegion label="Loading match">
          <Skeleton className="h-3 w-28" />
          <div className="mt-6 flex items-center gap-3">
            <Skeleton className="cut-tr h-6 w-20" />
            <Skeleton className="h-3 w-32" />
          </div>
          <Skeleton className="mt-4 h-11 w-3/4 md:h-12" />
          <PanelSkeleton lines={2} className="mt-6" />
          <div className="mt-8 space-y-2">
            <PanelSkeleton lines={1} className="p-4" />
            <PanelSkeleton lines={1} className="p-4" />
          </div>
        </SkeletonRegion>
      </div>
    )
  }

  if (!match) {
    return (
      <div className="mx-auto max-w-4xl px-5 py-20">
        <h1 className="text-4xl">{loadError ? 'Could not load the match' : 'Match not found'}</h1>
        {loadError && <p className="mt-3 text-val-muted">{loadError}</p>}
        <Link to="/tournaments" className="mt-3 inline-block text-val-red hover:underline">
          Back to tournaments
        </Link>
      </div>
    )
  }

  // A main admin, or an admin of this match's tournament, keeps working.
  const isAdmin = canManage(match.tournamentId)
  const tournamentPath = `/tournaments/${match.tournamentSlug || match.tournamentId}`

  if (match.isLocked && !isAdmin) {
    return (
      <div className="mx-auto max-w-4xl px-5 py-12">
        <Link
          to={tournamentPath}
          className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
        >
          <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
          {match.tournamentName || 'Tournament'}
        </Link>

        <div className="mt-6 flex flex-wrap items-center gap-3">
          <Chip tone="soon">{matchStatusLabel(match.status)}</Chip>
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

  const played = match.status === 'Done' || match.status === 'Forfeit' || match.status === 'Bye'
  // A forfeit with no winner means both teams withdrew: there is no result to revert.
  const canRevert = match.canRevert
  const ready = match.teamAName && match.teamBName && !played

  return (
    <div className="mx-auto max-w-4xl px-5 py-12">
      <Link
        to={tournamentPath}
        className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
      >
        <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
        {match.tournamentName || 'Tournament'}
      </Link>

      <div className="mt-6 flex flex-wrap items-center gap-3">
        <Chip tone={statusTone(match.status)}>{matchStatusLabel(match.status)}</Chip>
        <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
          {match.roundName} - BO{match.bestOf}
        </span>
        {match.scheduledAt && (
          <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
            {new Date(match.scheduledAt).toLocaleString('en-GB', {
              day: '2-digit',
              month: 'short',
              hour: '2-digit',
              minute: '2-digit',
            })}
          </span>
        )}
        {match.scheduledAt &&
          match.status !== 'Done' &&
          match.status !== 'Forfeit' &&
          match.status !== 'Bye' && (
            <Countdown
              target={match.scheduledAt}
              label="Starts in"
              pastLabel={match.status === 'AwaitingResult' ? 'Live now' : 'Started'}
              className="text-xs uppercase tracking-[0.08em] text-val-red"
            />
          )}
      </div>

      <Panel className="mt-6 p-6">
        <div className="grid grid-cols-[1fr_auto_1fr] items-center gap-4">
          <div className="text-right">
            <p className="font-display text-2xl leading-tight">{match.teamAName ?? 'TBD'}</p>
            {match.winnerTeamId === match.teamAId && played && (
              <p className="mt-1 text-xs uppercase tracking-[0.08em] text-val-red">Winner</p>
            )}
          </div>
          <div className="font-display text-4xl tabular text-val-white/80">
            {played
              ? `${match.teamAScore} - ${match.teamBScore}`
              : match.teamAMapWins + match.teamBMapWins > 0
                ? `${match.teamAMapWins} - ${match.teamBMapWins}`
                : 'vs'}
          </div>
          <div>
            <p className="font-display text-2xl leading-tight">{match.teamBName ?? 'TBD'}</p>
            {match.winnerTeamId === match.teamBId && played && (
              <p className="mt-1 text-xs uppercase tracking-[0.08em] text-val-red">Winner</p>
            )}
          </div>
        </div>
      </Panel>

      {match.maps.length > 0 && (
        <div className="mt-8">
          <SectionTitle label="Maps" title="In play order" />
          <div className="mt-4 space-y-2">
            {match.maps.map((map) => (
              <Panel key={map.mapNumber} className="flex items-center justify-between px-4 py-3">
                <div className="flex items-center gap-3">
                  <span className="text-lg text-val-muted tabular">M{map.mapNumber}</span>
                  <span className="text-sm">{map.mapName}</span>
                </div>
                <div className="flex items-center gap-4">
                  {map.teamAScore !== null && map.teamBScore !== null && (
                    <span className="text-lg tabular text-val-white/85">
                      {map.teamAScore} - {map.teamBScore}
                    </span>
                  )}
                  <span className="text-xs uppercase text-val-muted">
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
                </div>
              </Panel>
            ))}
          </div>
        </div>
      )}

      {signedIn && ready && (
        <div className="mt-8 flex flex-wrap items-center gap-3">
          {veto ? (
            <Button to={`/matches/${match.id}/veto`} variant="ghost">
              {veto.state === 'Completed' ? 'Veto result' : 'Open veto'}
            </Button>
          ) : vetoForbidden ? null : (
            <Button
              variant="ghost"
              disabled={busy}
              onClick={() => run(() => startVeto(match.id), 'Veto started.')}
            >
              Start veto
            </Button>
          )}
          <span className="text-xs text-val-muted">
            {veto && veto.state === 'InProgress'
              ? `Step ${veto.currentStepNumber} of ${veto.totalSteps}`
              : 'Only the two captains and the admin can run the veto.'}
          </span>
        </div>
      )}


      {chats !== null && (
        <div className="mt-10 border-t border-line-soft pt-8">
          <SectionTitle label="Match room" title="Chat and screenshots" />
          {channels.length > 0 && (
            <div className="mt-4 flex flex-wrap gap-2">
              {[
                { key: 'shared', label: 'Match chat' },
                ...channels.map((channel) => ({
                  key: String(channel.teamId),
                  // A captain's private room is "Admin"; the admin sees
                  // one tab per team, named for the team.
                  label: isAdmin ? channel.teamName : 'Admin',
                })),
              ].map((tab) => (
                <button
                  key={tab.key}
                  onClick={() => openChatTab(tab.key)}
                  className={`relative border px-3 py-1.5 text-xs font-semibold uppercase tracking-[0.08em] transition-colors ${
                    activeChat === tab.key
                      ? 'border-val-red bg-surface-2 text-val-white'
                      : 'border-line text-val-muted hover:border-val-red/50 hover:text-val-white'
                  }`}
                >
                  {tab.label}
                  {unread.includes(tab.key) && (
                    <span
                      aria-label="Unread messages"
                      className="absolute -right-1 -top-1 h-2 w-2 rounded-full bg-val-red"
                    />
                  )}
                </button>
              ))}
            </div>
          )}
          {roomStatus === 'offline' && (
            <p className="mt-2 flex items-center gap-3 text-xs uppercase tracking-[0.08em] text-val-muted">
              Live updates are off.
              <button
                onClick={() => setReconnectNonce((n) => n + 1)}
                className="cursor-pointer text-val-red transition-colors hover:text-val-white"
              >
                Reconnect
              </button>
            </p>
          )}

          <Panel className="mt-4 p-4">
            {(chats[activeChat] ?? []).length === 0 ? (
              <p className="text-xs text-val-muted">
                {activeChat === 'shared'
                  ? 'Nothing here yet. The captain posts the result screenshot and the admin enters the score.'
                  : isAdmin
                    ? 'Nothing here yet. This room is private between you and this team\'s captain.'
                    : 'Nothing here yet. This room is private between you and the admin — the other captain cannot see it.'}
              </p>
            ) : (
              <div
                ref={chatBox}
                onScroll={(e) => {
                  const box = e.currentTarget
                  chatNearBottom.current =
                    box.scrollHeight - box.scrollTop - box.clientHeight < 80
                }}
                className="max-h-[28rem] space-y-3 overflow-y-auto pr-1"
              >
                {chatHasMore[activeChat] && (
                  <button
                    type="button"
                    disabled={loadingOlder}
                    onClick={() => void loadOlderChat()}
                    className="w-full border border-line px-3 py-1.5 text-xs font-semibold uppercase tracking-[0.08em] text-val-muted hover:border-val-red/50 hover:text-val-white disabled:opacity-50"
                  >
                    {loadingOlder ? 'Loading...' : 'Load older messages'}
                  </button>
                )}
                {(chats[activeChat] ?? []).map((message) => (
                  <div key={message.id} className="border border-line-soft px-3 py-2">
                    <div className="flex items-baseline justify-between gap-3">
                      <span className="text-xs uppercase tracking-[0.08em] text-val-white/80">
                        {message.senderName}
                      </span>
                      <span className="text-xs text-val-muted">
                        {new Date(message.sentAt).toLocaleString()}
                      </span>
                    </div>
                    {message.body && <p className="mt-1 whitespace-pre-wrap text-sm">{message.body}</p>}
                    {message.imageUrl && (
                      <a href={imageSrc(message.imageUrl)} target="_blank" rel="noreferrer">
                        <img
                          src={imageSrc(message.imageUrl)}
                          alt="Result screenshot"
                          loading="lazy"
                          className="mt-2 max-h-64 border border-line-soft"
                        />
                      </a>
                    )}
                  </div>
                ))}
                <div ref={chatEnd} />
              </div>
            )}

            <div className="mt-4 flex flex-wrap items-center gap-2">
              <input
                value={chatBody}
                onChange={(e) => setChatBody(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && !e.shiftKey) {
                    e.preventDefault()
                    void submitChat()
                  }
                }}
                placeholder={
                  played
                    ? 'This match is over.'
                    : activeChat === 'shared'
                      ? 'Party code, map result...'
                      : isAdmin
                        ? 'Private message to this captain...'
                        : 'Private message to the admin...'
                }
                disabled={played}
                className="min-w-0 flex-1 border border-line bg-ink px-3 py-2 text-sm outline-none placeholder:text-val-muted/60 focus:border-val-red"
              />
              <label
                className={`border border-line px-3 py-2 text-xs uppercase tracking-[0.08em] text-val-muted ${
                  played ? 'cursor-not-allowed opacity-50' : 'cursor-pointer hover:text-val-white'
                }`}
              >
                {chatFile ? chatFile.name.slice(0, 18) : 'Screenshot'}
                <input
                  type="file"
                  accept="image/png,image/jpeg,image/webp"
                  className="hidden"
                  disabled={played}
                  onChange={(e) => {
                    const file = e.target.files?.[0] ?? null
                    // Same pre-compression size check as the ticket forms: refuse here
                    // with a clear message instead of after a full upload.
                    const sizeError = imageSizeError(file)
                    if (sizeError) toast.error(sizeError)
                    else setChatFile(file)
                    // Reset so the same file can be picked again after sending.
                    e.target.value = ''
                  }}
                />
              </label>
              {chatFile && !played && (
                <button
                  type="button"
                  onClick={() => setChatFile(null)}
                  className="text-xs uppercase tracking-[0.08em] text-val-muted hover:text-val-red"
                >
                  Clear
                </button>
              )}
              <Button size="sm" disabled={played || chatBusy || (!chatBody.trim() && !chatFile)} onClick={() => void submitChat()}>
                Send
              </Button>
            </div>
          </Panel>
        </div>
      )}

      {isAdmin && (
        <div className="mt-10 border-t border-line-soft pt-8">
          <SectionTitle label="Admin" title="Result and schedule" />

          <div className="mt-5 grid gap-6 md:grid-cols-2">
            <Panel className="p-5">
              <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Match time</p>
              {match.scheduledAtInherited && match.scheduledAt && (
                <p className="mt-1 text-xs text-val-muted">
                  Following the round time ({new Date(match.scheduledAt).toLocaleString('en-GB')}).
                  Set a time here only to override it for this match.
                </p>
              )}
              <div className="mt-3 space-y-3">
                <Field
                  label="Scheduled at"
                  type="datetime-local"
                  value={time}
                  onChange={(e) => setTime(e.target.value)}
                />
                <div className="flex gap-2">
                  <Button
                    size="sm"
                    disabled={busy}
                    onClick={() =>
                      run(
                        () => setMatchTime(match.id, time ? new Date(time).toISOString() : null),
                        'Time saved.',
                      )
                    }
                  >
                    Save time
                  </Button>
                  {match.ownScheduledAt && (
                    <Button
                      size="sm"
                      variant="quiet"
                      disabled={busy}
                      onClick={() =>
                        run(() => setMatchTime(match.id, null), 'Override cleared; back to the round time.')
                      }
                    >
                      Clear override
                    </Button>
                  )}
                </div>
              </div>
            </Panel>

            <Panel className="p-5">
              <div className="flex items-center justify-between">
                <p className="text-xs uppercase tracking-[0.08em] text-val-muted">
                  Maps {played ? '(confirmed)' : ''}
                </p>
                <span className="text-sm tabular text-val-white/70">
                  {match.teamAMapWins} - {match.teamBMapWins}
                </span>
              </div>

              {match.resultLocked && (
                <p className="mt-2 text-xs text-val-muted">
                  A later match already depends on this result, so it is locked. Revert that match
                  first — if its series is still running, finish it first.
                </p>
              )}

              <p className="mt-2 text-xs text-val-muted">
                Left box is {match.teamAName ?? 'team A'}, right is {match.teamBName ?? 'team B'}.
              </p>

              {match.maps.length === 0 && (
                <p className="mt-3 text-xs text-val-muted">
                  Finish the veto first. Each map then shows up here for its score.
                </p>
              )}

              <div className="mt-3 space-y-2">
                {match.maps.map((map) => {
                  const entered = map.teamAScore !== null && map.teamBScore !== null
                  const draft = mapScores[map.mapNumber] ?? { a: '', b: '' }
                  // Maps are entered in order; only the next one is editable.
                  const isNext =
                    !entered &&
                    match.maps
                      .filter((m) => m.teamAScore === null)
                      .every((m) => m.mapNumber >= map.mapNumber)
                  const draftValid =
                    draft.a !== '' && draft.b !== '' &&
                    validMapScore(Number(draft.a), Number(draft.b))
                  return (
                    <div key={map.mapNumber} className="border border-line-soft px-3 py-2.5">
                      <div className="flex items-center justify-between gap-3">
                        <p className="min-w-0 truncate text-sm">
                          <span className="tabular text-val-muted">M{map.mapNumber}</span>{' '}
                          {map.mapName}
                        </p>
                        {entered && (
                          <span className="flex items-center gap-3">
                            <span className="text-sm tabular text-val-white/85">
                              {map.teamAScore} - {map.teamBScore}
                            </span>
                            {!played &&
                              map.mapNumber ===
                                Math.max(
                                  ...match.maps
                                    .filter((m) => m.teamAScore !== null)
                                    .map((m) => m.mapNumber),
                                ) && (
                                <Button
                                  size="sm"
                                  variant="ghost"
                                  disabled={busy || match.resultLocked}
                                  onClick={() => {
                                    if (
                                      window.confirm(
                                        `Remove the map ${map.mapNumber} result (${map.teamAScore}-${map.teamBScore})? It can be entered again.`,
                                      )
                                    ) {
                                      run(
                                        () => removeLastMapResult(match.id, map.mapNumber),
                                        `Map ${map.mapNumber} result removed.`,
                                      )
                                    }
                                  }}
                                >
                                  Remove
                                </Button>
                              )}
                          </span>
                        )}
                      </div>

                      {!entered && played && (
                        <p className="mt-2 text-xs text-val-muted">
                          Not played — the series was already decided.
                        </p>
                      )}
                      {!entered && !played && (
                        <div className="mt-2 flex items-center gap-2">
                          <input
                            type="number"
                            min={0}
                            disabled={!isNext}
                            value={draft.a}
                            onChange={(e) => setMapScore(map.mapNumber, 'a', e.target.value)}
                            className="w-20 border border-line bg-ink px-2 py-2 text-center text-sm tabular outline-none focus:border-val-red"
                          />
                          <span className="text-val-muted">-</span>
                          <input
                            type="number"
                            min={0}
                            disabled={!isNext}
                            value={draft.b}
                            onChange={(e) => setMapScore(map.mapNumber, 'b', e.target.value)}
                            className="w-20 border border-line bg-ink px-2 py-2 text-center text-sm tabular outline-none focus:border-val-red"
                          />
                          <Button
                            size="sm"
                            disabled={busy || !isNext || !draftValid || match.resultLocked}
                            onClick={() =>
                              run(
                                () => enterMapResult(match.id, map.mapNumber, Number(draft.a), Number(draft.b)),
                                `Map ${map.mapNumber} saved.`,
                              )
                            }
                          >
                            Approve
                          </Button>
                        </div>
                      )}
                    </div>
                  )
                })}
              </div>

              {canRevert && (
                <div className="mt-4">
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy || match.resultLocked}
                    onClick={() => {
                      if (window.confirm('Revert this result? The bracket unwinds from here.'))
                        run(() => revertResult(match.id), 'Result reverted.')
                    }}
                  >
                    Revert
                  </Button>
                </div>
              )}
            </Panel>

            <Panel className="p-5">
              <p className="text-xs uppercase tracking-[0.08em] text-val-muted">No-show</p>
              <p className="mt-2 text-xs text-val-muted">
                If a team does not turn up, give the match to the other side. It counts as a clean sweep and
                the bracket moves on.
              </p>
              <div className="mt-3 flex flex-wrap gap-2">
                <Button
                  size="sm"
                  variant="quiet"
                  disabled={busy || played || match.resultLocked || !match.teamAId || !match.teamBId}
                  onClick={() => {
                    if (window.confirm(`${match.teamAName ?? 'Team A'} no-show? ${match.teamBName ?? 'Team B'} takes the match by forfeit and the bracket moves on.`))
                      run(
                        () => forfeitMatch(match.id, match.teamBId!),
                        `${match.teamBName ?? 'Team B'} takes it by forfeit.`,
                      )
                  }}
                >
                  {match.teamAName ?? 'Team A'} no-show
                </Button>
                <Button
                  size="sm"
                  variant="quiet"
                  disabled={busy || played || match.resultLocked || !match.teamAId || !match.teamBId}
                  onClick={() => {
                    if (window.confirm(`${match.teamBName ?? 'Team B'} no-show? ${match.teamAName ?? 'Team A'} takes the match by forfeit and the bracket moves on.`))
                      run(
                        () => forfeitMatch(match.id, match.teamAId!),
                        `${match.teamAName ?? 'Team A'} takes it by forfeit.`,
                      )
                  }}
                >
                  {match.teamBName ?? 'Team B'} no-show
                </Button>
              </div>
            </Panel>
          </div>
        </div>
      )}
    </div>
  )
}
