import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { closeGuestTicket, getGuestTicket, replyGuestTicket } from '../api/tickets'
import TicketThread from '../components/TicketThread'
import { Button, EmptyState, Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import { errorMessage } from '../lib/api'
import type { SupportTicket } from '../types'

// A guest ticket behind its secret emailed link: no account, the link is
// the credential. Closing deletes the ticket completely, so after that
// this page only says so — the link stops working.
export default function GuestTicketPage() {
  const { token = '' } = useParams()
  const [ticket, setTicket] = useState<SupportTicket | null>(null)
  const [deleted, setDeleted] = useState(false)

  const query = useQuery({
    queryKey: ['guest-ticket', token],
    queryFn: () => getGuestTicket(token),
    retry: false,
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
      ) : query.isError ? (
        <div className="mt-10">
          <EmptyState
            title="This link does not open a ticket"
            hint="It may be an old link, or the ticket was already closed and deleted. Ask for a new link on the support page."
          />
          <div className="mt-6 text-center">
            <Button to="/support" size="sm" variant="ghost">
              Go to support
            </Button>
          </div>
          <p className="mt-4 text-center text-[13px] text-val-muted">{errorMessage(query.error)}</p>
        </div>
      ) : (
        shown && (
          <Panel className="mt-10 p-6 sm:p-8">
            <TicketThread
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
