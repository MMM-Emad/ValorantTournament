import { useRef, useState } from 'react'
import { closeTicket, replyTicket } from '../api/tickets'
import { errorMessage } from '../lib/api'
import { imageSizeError } from '../lib/imageUpload'
import { toast } from '../lib/toast'
import type { SupportTicket } from '../types'
import { Button, Chip } from './ui'
import { formatDate } from './TournamentCard'

// One ticket conversation, shared by the player's Support page, the
// admin queue and the guest's secret-link page. `viewerIsAdmin` only
// decides which side is "mine" for alignment; the server decides who may
// read or write at all. Guests reply/close through their token, so those
// two actions can be injected; a guest ticket deletes outright on close.
export default function TicketThread({
  ticket,
  viewerIsAdmin,
  onUpdated,
  onReply,
  onClose,
}: {
  ticket: SupportTicket
  viewerIsAdmin: boolean
  onUpdated: (ticket: SupportTicket) => void
  onReply?: (body: string, image: File | null) => Promise<SupportTicket>
  onClose?: () => Promise<{ ticket: SupportTicket; deleted: boolean }>
}) {
  const [body, setBody] = useState('')
  const [image, setImage] = useState<File | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const fileRef = useRef<HTMLInputElement | null>(null)
  const open = ticket.status === 'Open'
  const atCap = ticket.messageCount >= 50

  async function send() {
    if (busy || (!body.trim() && !image)) return
    setBusy(true)
    setError('')
    try {
      const updated = onReply ? await onReply(body, image) : await replyTicket(ticket.id, body, image)
      setBody('')
      setImage(null)
      if (fileRef.current) fileRef.current.value = ''
      onUpdated(updated)
      toast.success('Reply sent.')
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function close() {
    if (busy) return
    const confirmText = ticket.isGuest
      ? 'Close this guest ticket? It is deleted completely, right away — there is no undo.'
      : 'Close this ticket? Your newest three closed tickets stay readable for up to 30 days.'
    if (!window.confirm(confirmText)) return
    setBusy(true)
    setError('')
    try {
      const updated = onClose ? (await onClose()).ticket : await closeTicket(ticket.id)
      onUpdated(updated)
      toast.success(ticket.isGuest ? 'Ticket closed and deleted.' : 'Ticket closed.')
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="break-words text-3xl">{ticket.title}</h2>
          <p className="mt-1.5 text-[13px] text-val-muted">
            {ticket.category}
            {ticket.tournamentName ? ` · ${ticket.tournamentName}` : ''}
            {viewerIsAdmin
              ? ` · ${ticket.userName}${ticket.isGuest ? ` (guest${ticket.guestEmail ? `, ${ticket.guestEmail}` : ''})` : ''}`
              : ''}{' '}
            · opened {formatDate(ticket.createdAt)}
          </p>
        </div>
        <span className="flex gap-2">
          {ticket.isGuest && <Chip tone="muted">Guest</Chip>}
          <Chip tone={open ? 'soon' : 'done'}>{ticket.status}</Chip>
        </span>
      </div>

      <div className="mt-6 space-y-3">
        {ticket.messages.map((message) => {
          const mine = message.fromAdmin === viewerIsAdmin
          return (
            <div key={message.id} className={`flex ${mine ? 'justify-end' : 'justify-start'}`}>
              <div
                className={`max-w-[85%] border px-4 py-3 sm:max-w-[75%] ${
                  mine ? 'border-val-red/40 bg-val-red/10' : 'border-line bg-surface/60'
                }`}
              >
                <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                  {message.fromAdmin ? 'Admin' : message.senderName} · {formatDate(message.sentAt)}
                </p>
                {message.body && (
                  <p className="mt-1.5 whitespace-pre-line break-words text-sm leading-relaxed text-val-white">
                    {message.body}
                  </p>
                )}
                {message.imageUrl && (
                  <a href={message.imageUrl} target="_blank" rel="noreferrer" className="mt-2 block">
                    <img
                      src={message.imageUrl}
                      alt="Screenshot"
                      className="max-h-72 w-auto border border-line"
                      loading="lazy"
                    />
                  </a>
                )}
              </div>
            </div>
          )
        })}
      </div>

      {open ? (
        <div className="mt-6 border-t border-line-soft pt-5">
          {atCap ? (
            <p className="text-sm text-val-muted">
              This ticket has reached 50 messages. Close it and open a new one if you still need
              help.
            </p>
          ) : (
            <>
              <textarea
                value={body}
                onChange={(e) => setBody(e.target.value)}
                rows={4}
                maxLength={2000}
                placeholder="Write a reply…"
                className="w-full border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
              />
              <div className="mt-3 flex flex-wrap items-center gap-3">
                <label className="cursor-pointer text-xs font-semibold uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-white">
                  {image ? image.name : 'Attach screenshot'}
                  <input
                    ref={fileRef}
                    type="file"
                    accept="image/png,image/jpeg,image/webp"
                    className="hidden"
                    onChange={(e) => {
                      const file = e.target.files?.[0] ?? null
                      const sizeError = imageSizeError(file)
                      if (sizeError) {
                        setError(sizeError)
                        setImage(null)
                        e.target.value = ''
                      } else {
                        setError('')
                        setImage(file)
                      }
                    }}
                  />
                </label>
                {image && (
                  <button
                    type="button"
                    onClick={() => {
                      setImage(null)
                      if (fileRef.current) fileRef.current.value = ''
                    }}
                    className="text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
                  >
                    Remove
                  </button>
                )}
                <span className="ml-auto flex gap-2">
                  <Button size="sm" variant="ghost" disabled={busy} onClick={() => void close()}>
                    Close ticket
                  </Button>
                  <Button
                    size="sm"
                    disabled={busy || (!body.trim() && !image)}
                    onClick={() => void send()}
                  >
                    Send reply
                  </Button>
                </span>
              </div>
            </>
          )}
          {error && <p className="mt-3 text-sm text-val-red">{error}</p>}
        </div>
      ) : (
        <p className="mt-6 border-t border-line-soft pt-5 text-sm text-val-muted">
          This ticket is closed and read-only. It is deleted 30 days after closing, or sooner
          once three newer closed tickets replace it
          {ticket.closedAt ? ` (closed ${formatDate(ticket.closedAt)})` : ''}.
        </p>
      )}
    </div>
  )
}
