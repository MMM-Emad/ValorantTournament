import { useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createTicket, getMyTicket } from '../api/tickets'
import { listTournaments } from '../api/tournaments'
import TicketThread from '../components/TicketThread'
import { Button, Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import { errorMessage } from '../lib/api'
import { toast } from '../lib/toast'
import type { MyTicket, SupportTicket, TicketCategory } from '../types'

const categories: TicketCategory[] = ['Account', 'Tournament', 'Match', 'Other']

// One open ticket per player: the page is either that conversation, or the
// form to start one (with the last closed ticket readable underneath).
export default function SupportPage() {
  const queryClient = useQueryClient()
  const { data, isLoading, isError, error, refetch } = useQuery({
    queryKey: ['my-ticket'],
    queryFn: getMyTicket,
  })
  const tournaments = useQuery({
    queryKey: ['tournaments', 'all'],
    queryFn: () => listTournaments(),
    enabled: !data?.open,
  })

  const [title, setTitle] = useState('')
  const [category, setCategory] = useState<TicketCategory>('Other')
  const [tournamentId, setTournamentId] = useState<number | ''>('')
  const [body, setBody] = useState('')
  const [image, setImage] = useState<File | null>(null)
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState('')
  const fileRef = useRef<HTMLInputElement | null>(null)

  function applyUpdated(ticket: SupportTicket) {
    queryClient.setQueryData<MyTicket>(['my-ticket'], (prev) =>
      ticket.status === 'Open'
        ? { open: ticket, latestClosed: prev?.latestClosed ?? null }
        : { open: null, latestClosed: ticket },
    )
  }

  async function submit() {
    if (busy) return
    setBusy(true)
    setFormError('')
    try {
      const ticket = await createTicket({
        title: title.trim(),
        category,
        tournamentId: tournamentId === '' ? null : tournamentId,
        body,
        image,
      })
      setTitle('')
      setBody('')
      setImage(null)
      if (fileRef.current) fileRef.current.value = ''
      applyUpdated(ticket)
      toast.success('Ticket opened. We will reply here.')
    } catch (e) {
      setFormError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  const inputClass =
    'w-full border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red'
  const labelClass = 'text-xs font-semibold uppercase tracking-[0.08em] text-val-muted'

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get help" title="Support" />
      <p className="mt-6 max-w-xl text-sm leading-relaxed text-val-muted">
        One open ticket at a time. An admin replies in the same conversation, and a closed ticket
        stays readable for 30 days before it is deleted.
      </p>

      {isLoading && (
        <SkeletonRegion label="Loading your ticket" className="mt-10">
          <PanelSkeleton lines={4} className="p-6" />
        </SkeletonRegion>
      )}

      {isError && (
        <div className="mt-10 flex items-start justify-between gap-4 border border-val-red/50 bg-val-red/10 px-4 py-3">
          <p className="text-sm text-val-red">{errorMessage(error)}</p>
          <button
            type="button"
            onClick={() => void refetch()}
            className="shrink-0 text-xs font-semibold uppercase tracking-[0.08em] text-val-red hover:underline"
          >
            Retry
          </button>
        </div>
      )}

      {data?.open && (
        <Panel className="mt-10 p-6 sm:p-8">
          <TicketThread ticket={data.open} viewerIsAdmin={false} onUpdated={applyUpdated} />
        </Panel>
      )}

      {data && !data.open && (
        <Panel className="mt-10 p-6 sm:p-8">
          <h2 className="text-3xl">Open a ticket</h2>
          <div className="mt-6 space-y-4">
            <label className="block">
              <span className={labelClass}>Title</span>
              <input
                value={title}
                onChange={(e) => setTitle(e.target.value)}
                maxLength={80}
                placeholder="Short summary of the problem"
                className={`${inputClass} mt-2`}
              />
            </label>
            <div className="grid gap-4 sm:grid-cols-2">
              <label className="block">
                <span className={labelClass}>Category</span>
                <select
                  value={category}
                  onChange={(e) => setCategory(e.target.value as TicketCategory)}
                  className={`${inputClass} mt-2`}
                >
                  {categories.map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
              </label>
              <label className="block">
                <span className={labelClass}>Tournament (optional)</span>
                <select
                  value={tournamentId}
                  onChange={(e) =>
                    setTournamentId(e.target.value === '' ? '' : Number(e.target.value))
                  }
                  className={`${inputClass} mt-2`}
                >
                  <option value="">Not about a tournament</option>
                  {(tournaments.data ?? []).map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.name}
                    </option>
                  ))}
                </select>
              </label>
            </div>
            <label className="block">
              <span className={labelClass}>Message</span>
              <textarea
                value={body}
                onChange={(e) => setBody(e.target.value)}
                rows={5}
                maxLength={2000}
                placeholder="What happened, and what did you expect?"
                className={`${inputClass} mt-2`}
              />
            </label>
            <div className="flex flex-wrap items-center gap-3">
              <label className="cursor-pointer text-xs font-semibold uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-white">
                {image ? image.name : 'Attach screenshot'}
                <input
                  ref={fileRef}
                  type="file"
                  accept="image/png,image/jpeg,image/webp"
                  className="hidden"
                  onChange={(e) => setImage(e.target.files?.[0] ?? null)}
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
              <span className="ml-auto">
                <Button
                  size="sm"
                  disabled={busy || !title.trim() || (!body.trim() && !image)}
                  onClick={() => void submit()}
                >
                  Open ticket
                </Button>
              </span>
            </div>
            {formError && <p className="text-sm text-val-red">{formError}</p>}
          </div>
        </Panel>
      )}

      {data && !data.open && data.latestClosed && (
        <Panel className="mt-6 p-6 sm:p-8">
          <p className="label">Last closed ticket</p>
          <div className="mt-4">
            <TicketThread
              ticket={data.latestClosed}
              viewerIsAdmin={false}
              onUpdated={applyUpdated}
            />
          </div>
        </Panel>
      )}
    </div>
  )
}
