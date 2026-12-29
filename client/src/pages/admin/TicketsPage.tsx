import { useEffect, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { getTicket, listTickets } from '../../api/tickets'
import TicketThread from '../../components/TicketThread'
import { formatDate } from '../../components/TournamentCard'
import {
  Button,
  Chip,
  EmptyState,
  Panel,
  PanelSkeleton,
  SkeletonRegion,
} from '../../components/ui'
import { errorMessage } from '../../lib/api'
import type { SupportTicket, TicketList } from '../../types'

// The admin support queue. The API scopes it: every ticket for a main
// admin, only their own tournaments' for a tournament admin. Open first,
// then recent activity, 20 to a page — fetched on open and after actions,
// never polled.
export default function TicketsPage() {
  const queryClient = useQueryClient()
  const [page, setPage] = useState(1)
  const [searchInput, setSearchInput] = useState('')
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<number | null>(null)

  const list = useQuery({
    queryKey: ['tickets', page, search],
    queryFn: () => listTickets(page, search),
  })
  const detail = useQuery({
    queryKey: ['ticket', selectedId],
    queryFn: () => getTicket(selectedId!),
    enabled: selectedId !== null,
  })

  // Opening a ticket marks it read on the server; mirror that in the
  // list cache or the red dot stays lit until the next list refetch.
  const detailId = detail.data?.id
  useEffect(() => {
    if (detailId === undefined) return
    queryClient.setQueriesData<TicketList>(
      { queryKey: ['tickets'] },
      (prev) =>
        prev
          ? {
              ...prev,
              items: prev.items.map((item) =>
                item.id === detailId ? { ...item, unreadForAdmin: false } : item,
              ),
            }
          : prev,
    )
  }, [detailId, queryClient])

  function applyUpdated(ticket: SupportTicket) {
    // A closed guest ticket was deleted outright: drop the selection
    // instead of showing a thread that no longer exists.
    if (ticket.isGuest && ticket.status === 'Closed') {
      setSelectedId(null)
      queryClient.removeQueries({ queryKey: ['ticket', ticket.id] })
    } else {
      queryClient.setQueryData(['ticket', ticket.id], ticket)
    }
    void queryClient.invalidateQueries({ queryKey: ['tickets'] })
  }

  const data = list.data

  return (
    <div className="mx-auto max-w-6xl px-5 py-12">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Admin</p>
      </div>

      <div className="mt-5 flex flex-wrap items-end justify-between gap-6">
        <div>
          <h1 className="text-5xl">Tickets</h1>
          <p className="mt-2 text-sm text-val-muted">
            Player and guest support conversations, open ones first. Closing a guest ticket
            deletes it completely.
          </p>
        </div>
        {data && (
          <div className="cut-tl-br border border-line bg-surface/50 px-5 py-3">
            <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Open</p>
            <p className="mt-1 font-display text-2xl tabular">{data.openCount}</p>
          </div>
        )}
      </div>

      <form
        className="mt-8 flex flex-wrap gap-3"
        onSubmit={(e) => {
          e.preventDefault()
          setPage(1)
          setSearch(searchInput.trim())
        }}
      >
        <input
          value={searchInput}
          onChange={(e) => setSearchInput(e.target.value)}
          placeholder="Search title, player name or guest email"
          className="min-w-0 flex-1 basis-64 border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
        />
        <Button size="sm" variant="ghost" type="submit">
          Search
        </Button>
      </form>

      {list.isLoading && (
        <SkeletonRegion label="Loading tickets" className="mt-8 space-y-4">
          <PanelSkeleton lines={2} className="p-5" />
          <PanelSkeleton lines={2} className="p-5" />
          <PanelSkeleton lines={2} className="p-5" />
        </SkeletonRegion>
      )}

      {list.isError && (
        <div className="mt-8 flex items-start justify-between gap-4 border border-val-red/50 bg-val-red/10 px-4 py-3">
          <p className="text-sm text-val-red">{errorMessage(list.error)}</p>
          <button
            type="button"
            onClick={() => void list.refetch()}
            className="shrink-0 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
          >
            Retry
          </button>
        </div>
      )}

      {data && data.items.length === 0 && (
        <div className="mt-8">
          <EmptyState
            title={search ? 'No tickets match' : 'No tickets yet'}
            hint={
              search
                ? 'Try a different title or player name.'
                : 'When a player opens a support ticket, it lands here.'
            }
          />
        </div>
      )}

      {data && data.items.length > 0 && (
        <div className="mt-8 space-y-3">
          {data.items.map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => setSelectedId(item.id === selectedId ? null : item.id)}
              className={`panel-flat block w-full border px-5 py-4 text-left transition-colors hover:border-val-red/60 ${
                item.id === selectedId ? 'border-val-red/70' : 'border-line'
              }`}
            >
              <span className="flex flex-wrap items-center gap-3">
                {item.unreadForAdmin && item.status === 'Open' && (
                  <span aria-label="Unread" className="h-2 w-2 shrink-0 rounded-full bg-val-red" />
                )}
                <span className="min-w-0 flex-1 truncate text-sm font-semibold text-val-white">
                  {item.title}
                </span>
                {item.isGuest && <Chip tone="muted">Guest</Chip>}
                <Chip tone={item.status === 'Open' ? 'soon' : 'done'}>{item.status}</Chip>
              </span>
              <span className="mt-1.5 block text-[13px] text-val-muted">
                {item.userName}
                {item.isGuest && item.guestEmail ? ` (${item.guestEmail})` : ''} · {item.category}
                {item.tournamentName ? ` · ${item.tournamentName}` : ''} · {item.messageCount}{' '}
                {item.messageCount === 1 ? 'message' : 'messages'} · last activity{' '}
                {formatDate(item.lastMessageAt)}
              </span>
            </button>
          ))}
        </div>
      )}

      {data && data.totalPages > 1 && (
        <div className="mt-6 flex items-center justify-between">
          <Button
            size="sm"
            variant="ghost"
            disabled={page <= 1}
            onClick={() => setPage((p) => Math.max(1, p - 1))}
          >
            Previous
          </Button>
          <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
            Page {data.page} of {data.totalPages}
          </p>
          <Button
            size="sm"
            variant="ghost"
            disabled={page >= data.totalPages}
            onClick={() => setPage((p) => p + 1)}
          >
            Next
          </Button>
        </div>
      )}

      {selectedId !== null && detail.isLoading && (
        <SkeletonRegion label="Loading ticket" className="mt-8">
          <PanelSkeleton lines={4} className="p-6" />
        </SkeletonRegion>
      )}

      {selectedId !== null && detail.isError && (
        <div className="mt-8 flex items-start justify-between gap-4 border border-val-red/50 bg-val-red/10 px-4 py-3">
          <p className="text-sm text-val-red">{errorMessage(detail.error)}</p>
          <button
            type="button"
            onClick={() => void detail.refetch()}
            className="shrink-0 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
          >
            Retry
          </button>
        </div>
      )}

      {selectedId !== null && detail.data && (
        <Panel className="mt-8 p-6 sm:p-8">
          <TicketThread key={detail.data.id} ticket={detail.data} viewerIsAdmin onUpdated={applyUpdated} />
        </Panel>
      )}
    </div>
  )
}
