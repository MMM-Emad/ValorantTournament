import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { closeGuestTicket, getGuestTicket, replyGuestTicket } from '../api/tickets'
import TicketThread from '../components/TicketThread'
import { Button, EmptyState, Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import { errorMessage } from '../lib/api'
import { isNotFound } from '../api/http'
import type { SupportTicket } from '../types'

// A guest ticket behind its secret emailed link: no account, the link is
// the credential. Closing deletes the ticket completely, so after that
// this page only says so — the link stops working.
export default function GuestTicketPage() {
  // New links carry the token in the hash (never sent to a server);
  // links emailed before that carry it in the path. Either way it is
  // read once into memory and stripped from the address bar, so it
  // does not sit in browser history on a shared machine. Memory only:
  // a refresh loses it and the emailed link (or a fresh one) is the
  // way back in.
  const { token: pathToken = '' } = useParams()
  const readHashToken = () => {
    const hash = window.location.hash.slice(1)
    try {
      return decodeURIComponent(hash)
    } catch {
      return hash
    }
  }
  const [token, setToken] = useState(() => readHashToken() || pathToken)
  const [ticket, setTicket] = useState<SupportTicket | null>(null)
  const [deleted, setDeleted] = useState(false)

  // A fresh emailed link opened while this page is already mounted
  // (hash change, or the legacy path form) is a different credential:
  // drop the previous ticket's local state instead of showing it
  // under the new link.
  const [seenPathToken, setSeenPathToken] = useState(pathToken)
  if (pathToken !== seenPathToken) {
    setSeenPathToken(pathToken)
    if (pathToken) {
      setToken(readHashToken() || pathToken)
      setTicket(null)
      setDeleted(false)
    }
  }
  useEffect(() => {
    const onHash = () => {
      const next = readHashToken()
      if (!next) return
      setToken(next)
      setTicket(null)
      setDeleted(false)
      window.history.replaceState(null, '', '/support/guest')
    }
    window.addEventListener('hashchange', onHash)
    return () => window.removeEventListener('hashchange', onHash)
    // readHashToken reads the live location; it is stable enough.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (window.location.hash || pathToken)
      window.history.replaceState(null, '', '/support/guest')
  }, [pathToken])

  const query = useQuery({
    queryKey: ['guest-ticket', token],
    queryFn: () => getGuestTicket(token),
    retry: false,
    enabled: token.length > 0,
  })
  const shown = ticket ?? query.data

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get help" title="Support ticket" />
      <p className="mt-6 max-w-xl text-sm leading-relaxed text-val-muted">
        This private link is your way into the ticket — keep it to yourself. When the ticket is
        closed it is deleted completely.
      </p>

      {query.isLoading && (
        <SkeletonRegion label="Loading your ticket" className="mt-10">
          <PanelSkeleton lines={4} className="p-6" />
        </SkeletonRegion>
      )}

      {deleted ? (
        <div className="mt-10">
          <EmptyState
            title="Ticket closed and deleted"
            hint="Nothing of it is kept. If you still need help, open a new ticket."
          />
          <div className="mt-6 text-center">
            <Button to="/support" size="sm" variant="ghost">
              Open a new ticket
            </Button>
          </div>
        </div>
      ) : !token || (query.isError && isNotFound(query.error)) ? (
        <div className="mt-10">
          <EmptyState
            title="This link does not open a ticket"
            hint="It may be an old link, the page was refreshed, or the ticket was already closed and deleted. Open the link from your email again, or ask for a new one on the support page."
          />
          <div className="mt-6 text-center">
            <Button to="/support" size="sm" variant="ghost">
              Go to support
            </Button>
          </div>
        </div>
      ) : query.isError ? (
        // Network blip, 429 or 5xx: the link may be perfectly good.
        // Dressing this up as a dead link sends the guest to resend
        // (rotating a working credential) for a transient failure.
        <div className="mt-10">
          <EmptyState
            title="Could not load your ticket"
            hint="Your link is probably fine — the connection or the server hiccuped. Try again in a moment."
          />
          <p className="mt-4 text-center text-[13px] text-val-muted">
            {errorMessage(query.error)}
          </p>
          <div className="mt-6 text-center">
            <Button
              size="sm"
              variant="ghost"
              disabled={query.isFetching}
              onClick={() => void query.refetch()}
            >
              {query.isFetching ? 'Retrying…' : 'Retry'}
            </Button>
          </div>
        </div>
      ) : (
        shown && (
          <Panel className="mt-10 p-6 sm:p-8">
            <TicketThread
              key={shown.id}
              ticket={shown}
              viewerIsAdmin={false}
              onUpdated={setTicket}
              onReply={(body, image) => replyGuestTicket(token, body, image)}
              onClose={async () => {
                const result = await closeGuestTicket(token)
                setDeleted(true)
                return result
              }}
            />
          </Panel>
        )
      )}

      <p className="mt-8 text-[13px] text-val-muted">
        Have an account?{' '}
        <Link to="/login" className="text-val-red underline-offset-4 hover:underline">
          Sign in
        </Link>{' '}
        and use Support from your account instead.
      </p>
    </div>
  )
}
