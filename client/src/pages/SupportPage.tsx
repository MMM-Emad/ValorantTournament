import { useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createGuestTicket, createTicket, getMyTicket, resendGuestLink } from '../api/tickets'
import { listTournaments } from '../api/tournaments'
import TicketThread from '../components/TicketThread'
import { Button, Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import { errorMessage } from '../lib/api'
import { imageSizeError } from '../lib/imageUpload'
import { useSession } from '../lib/session'
import { toast } from '../lib/toast'
import type { MyTicket, SupportTicket, TicketCategory } from '../types'

const categories: TicketCategory[] = ['Account', 'Tournament', 'Match', 'Other']

export default function SupportPage() {
  const user = useSession()
  return user ? <PlayerSupport /> : <GuestSupport />
}

// One open ticket per player: the page is either that conversation, or the
// form to start one (with the last closed ticket readable underneath).
function PlayerSupport() {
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
        One open ticket at a time. An admin replies in the same conversation. Your newest three
        closed tickets stay readable for up to 30 days before they are deleted.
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
          <TicketThread key={data.open.id} ticket={data.open} viewerIsAdmin={false} onUpdated={applyUpdated} />
        </Panel>
      )}

      {data && !data.open && (
        <Panel className="mt-10 p-6 sm:p-8">
          <h2 className="text-3xl">Open a ticket</h2>
          <form
            className="mt-6 space-y-4"
            onSubmit={(e) => {
              e.preventDefault()
              void submit()
            }}
          >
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
                  onChange={(e) => {
                    const file = e.target.files?.[0] ?? null
                    const sizeError = imageSizeError(file)
                    if (sizeError) {
                      setFormError(sizeError)
                      setImage(null)
                      e.target.value = ''
                    } else {
                      setFormError('')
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
              <span className="ml-auto">
                <Button
                  size="sm"
                  type="submit"
                  disabled={busy || !title.trim() || (!body.trim() && !image)}
                >
                  Open ticket
                </Button>
              </span>
            </div>
            {formError && <p className="text-sm text-val-red">{formError}</p>}
          </form>
        </Panel>
      )}

      {data && !data.open && data.latestClosed && (
        <Panel className="mt-6 p-6 sm:p-8">
          <p className="label">Last closed ticket</p>
          <div className="mt-4">
            <TicketThread
              key={data.latestClosed.id}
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

// Signed out: for someone who cannot get into their account at all. One
// open guest ticket per email, 50 open in total, reached through a secret
// link we email — closing deletes it completely.
function GuestSupport() {
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [title, setTitle] = useState('')
  const [body, setBody] = useState('')
  const [image, setImage] = useState<File | null>(null)
  const [website, setWebsite] = useState('')
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState('')
  const [sent, setSent] = useState('')
  const [resendEmail, setResendEmail] = useState('')
  const [resendBusy, setResendBusy] = useState(false)
  const [resendNote, setResendNote] = useState('')
  const [resendError, setResendError] = useState('')
  const fileRef = useRef<HTMLInputElement | null>(null)
  const resendRef = useRef<HTMLInputElement | null>(null)
  const [searchParams] = useSearchParams()

  // The admin-reply email lands here with ?resend=1: put the guest
  // straight on the resend form instead of making them hunt for it.
  useEffect(() => {
    if (searchParams.get('resend') === '1') {
      resendRef.current?.scrollIntoView({ behavior: 'smooth', block: 'center' })
      resendRef.current?.focus({ preventScroll: true })
    }
  }, [searchParams])

  const inputClass =
    'w-full border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red'
  const labelClass = 'text-xs font-semibold uppercase tracking-[0.08em] text-val-muted'

  async function submit() {
    if (busy) return
    setBusy(true)
    setFormError('')
    try {
      const message = await createGuestTicket({
        name: name.trim(),
        email: email.trim(),
        title: title.trim(),
        body,
        image,
        website,
      })
      setSent(message)
      toast.success('Ticket opened. Check your email for your private link.')
    } catch (e) {
      setFormError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function resend() {
    if (resendBusy || !resendEmail.trim()) return
    setResendBusy(true)
    setResendNote('')
    setResendError('')
    try {
      setResendNote(await resendGuestLink(resendEmail.trim(), website))
    } catch (e) {
      setResendError(errorMessage(e))
    } finally {
      setResendBusy(false)
    }
  }

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get help" title="Support" />
      <p className="mt-6 max-w-xl text-sm leading-relaxed text-val-muted">
        Cannot sign in or create your account? Open a guest ticket. We email you a private link
        to follow it and reply — no account needed. One open ticket per email, and closing it
        deletes it completely.
      </p>

      {sent ? (
        <Panel className="mt-10 p-6 sm:p-8">
          <h2 className="text-3xl">Check your email</h2>
          <p className="mt-4 text-sm leading-relaxed text-val-muted">{sent}</p>
          <p className="mt-2 text-sm leading-relaxed text-val-muted">
            The link in that email is the only way back into your ticket, so keep it private. An
            admin replies there, and we email you when they do.
          </p>
        </Panel>
      ) : (
        <Panel className="mt-10 p-6 sm:p-8">
          <h2 className="text-3xl">Open a guest ticket</h2>
          <form
            className="mt-6 space-y-4"
            onSubmit={(e) => {
              e.preventDefault()
              void submit()
            }}
          >
            <div className="grid gap-4 sm:grid-cols-2">
              <label className="block">
                <span className={labelClass}>Your name</span>
                <input
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  maxLength={60}
                  placeholder="How should we call you?"
                  className={`${inputClass} mt-2`}
                />
              </label>
              <label className="block">
                <span className={labelClass}>Email</span>
                <input
                  type="email"
                  value={email}
                  onChange={(e) => setEmail(e.target.value)}
                  maxLength={256}
                  placeholder="you@example.com"
                  className={`${inputClass} mt-2`}
                />
              </label>
            </div>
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
            <label className="block">
              <span className={labelClass}>Message</span>
              <textarea
                value={body}
                onChange={(e) => setBody(e.target.value)}
                rows={5}
                maxLength={2000}
                placeholder="What happens when you try to sign in or register?"
                className={`${inputClass} mt-2`}
              />
            </label>
            {/* Honeypot: hidden from people, so anything in it came from a bot. */}
            <div className="hidden" aria-hidden="true">
              <label>
                <span>Leave this field empty</span>
                <input
                  type="text"
                  name="clutched_hp_field"
                  tabIndex={-1}
                  autoComplete="new-password"
                  value={website}
                  onChange={(e) => setWebsite(e.target.value)}
                />
              </label>
            </div>
            <div className="flex flex-wrap items-center gap-3">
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
                      setFormError(sizeError)
                      setImage(null)
                      e.target.value = ''
                    } else {
                      setFormError('')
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
              <span className="ml-auto">
                <Button
                  size="sm"
                  type="submit"
                  disabled={busy || !name.trim() || !email.trim() || !title.trim() || (!body.trim() && !image)}
                >
                  Open ticket
                </Button>
              </span>
            </div>
            {formError && <p className="text-sm text-val-red">{formError}</p>}
          </form>
        </Panel>
      )}

      <Panel className="mt-6 p-6 sm:p-8">
        <h2 className="text-2xl">Lost your ticket link?</h2>
        <p className="mt-3 text-sm leading-relaxed text-val-muted">
          Enter the email you opened the ticket with and we will send a fresh link. The old link
          stops working.
        </p>
        <form
          className="mt-4 flex flex-wrap gap-3"
          onSubmit={(e) => {
            e.preventDefault()
            void resend()
          }}
        >
          <input
            ref={resendRef}
            type="email"
            value={resendEmail}
            onChange={(e) => setResendEmail(e.target.value)}
            maxLength={256}
            placeholder="you@example.com"
            className={`${inputClass} min-w-64 flex-1`}
          />
          <Button
            size="sm"
            variant="ghost"
            type="submit"
            disabled={resendBusy || !resendEmail.trim()}
          >
            Send a new link
          </Button>
        </form>
        {resendNote && <p className="mt-3 text-sm text-val-muted">{resendNote}</p>}
        {resendError && <p className="mt-3 text-sm text-val-red">{resendError}</p>}
      </Panel>
    </div>
  )
}
