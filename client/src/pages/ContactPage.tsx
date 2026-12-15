import { useState, type FormEvent } from 'react'
import { sendFeedback } from '../api/feedback'
import { Alert } from '../components/AuthShell'
import { Button, Field, Panel, SectionTitle } from '../components/ui'
import { errorMessage } from '../lib/api'

export const CONTACT_EMAIL = 'mahmoudkhalifa.dev@gmail.com'

const HOST_SUBJECT = 'Hosting a tournament - Valorant 5v5'

const hostChecklist = [
  'Tournament name, and a line on what it is',
  'Format: single or double elimination, BO1, BO3 or BO5',
  'Start date and the registration deadline',
  'How many teams you expect',
  'Prize pool, if there is one',
]

export default function ContactPage() {
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [message, setMessage] = useState('')
  const [website, setWebsite] = useState('')
  const [error, setError] = useState('')
  const [sending, setSending] = useState(false)
  const [sent, setSent] = useState(false)

  async function onFeedback(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const body = message.trim()

    if (body.length < 5) {
      setError('Your message needs at least 5 characters.')
      return
    }

    setError('')
    setSending(true)
    try {
      await sendFeedback({ name: name.trim(), email: email.trim(), message: body, website })
      setName('')
      setEmail('')
      setMessage('')
      setWebsite('')
      setSent(true)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setSending(false)
    }
  }

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Get in touch" title="Contact" />

      <p className="mt-6 max-w-xl text-[14px] leading-relaxed text-val-muted">
        Run a tournament on the site, or tell us what to fix. Both land in the same inbox.
      </p>

      <section className="mt-10">
        <Panel className="p-6 sm:p-8">
          <div className="flex items-center gap-3">
            <span className="h-px w-8 bg-val-red" />
            <p className="label">Organisers</p>
          </div>
          <h3 className="mt-4 text-[22px]">Host a tournament</h3>
          <p className="mt-3 max-w-xl text-[14px] leading-relaxed text-val-muted">
            You can run your own Valorant 5v5 tournament here: registration, teams, the bracket, map
            veto and results, all on this site. Send the details and we will set it up with you.
          </p>

          <p className="mt-7 text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">
            Include in the message
          </p>
          <ul className="mt-3 space-y-2">
            {hostChecklist.map((item) => (
              <li key={item} className="flex items-start gap-3 text-[14px] text-val-white/80">
                <span className="mt-[10px] h-px w-4 shrink-0 bg-val-red" />
                {item}
              </li>
            ))}
          </ul>

          <div className="mt-8 border-t border-line-soft pt-6">
            <p className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">Email</p>
            <a
              href={'mailto:' + CONTACT_EMAIL + '?subject=' + encodeURIComponent(HOST_SUBJECT)}
              className="cut-btn mt-3 inline-flex h-[46px] items-center bg-val-red px-6 text-[15px] font-bold normal-case tracking-[0.01em] text-white transition-colors duration-200 hover:bg-val-red-dark"
            >
              {CONTACT_EMAIL}
            </a>
          </div>
        </Panel>
      </section>

      <section className="mt-10">
        <Panel className="p-6 sm:p-8">
          <div className="flex items-center gap-3">
            <span className="h-px w-8 bg-val-red" />
            <p className="label">Players</p>
          </div>
          <h3 className="mt-4 text-[22px]">Feedback</h3>
          <p className="mt-3 max-w-xl text-[14px] leading-relaxed text-val-muted">
            Played a tournament, or just had a look around? Tell us what worked and what did not.
            Name and email are optional.
          </p>

          {sent ? (
            <div className="mt-6">
              <Alert tone="success">Thanks, your feedback is in. We read every message.</Alert>
              <div className="mt-5">
                <Button variant="ghost" size="sm" onClick={() => setSent(false)}>
                  Send another
                </Button>
              </div>
            </div>
          ) : (
            <form onSubmit={onFeedback} noValidate className="mt-6 grid gap-5">
              <div className="grid gap-5 sm:grid-cols-2">
                <Field
                  label="Name (optional)"
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  placeholder="Your name"
                  maxLength={60}
                />
                <Field
                  label="Email (optional)"
                  type="email"
                  value={email}
                  onChange={(e) => setEmail(e.target.value)}
                  placeholder="you@example.com"
                  maxLength={120}
                />
              </div>

              <label className="block">
                <span className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">
                  Message
                </span>
                <textarea
                  value={message}
                  onChange={(e) => {
                    setMessage(e.target.value)
                    if (error) setError('')
                  }}
                  rows={5}
                  maxLength={2000}
                  placeholder="What do you want to tell us?"
                  className="mt-2 w-full resize-y border border-line bg-ink-2 px-4 py-3 text-[14px] font-medium text-val-white outline-none transition-colors duration-200 placeholder:text-val-muted/50 focus:border-val-red focus:shadow-[inset_2px_0_0_0_var(--color-val-red)]"
                />
              </label>

              {/* Honeypot: hidden from people, so anything in it came from a bot. */}
              <div className="hidden" aria-hidden="true">
                <label>
                  <span>Website</span>
                  <input
                    type="text"
                    name="website"
                    tabIndex={-1}
                    autoComplete="off"
                    value={website}
                    onChange={(e) => setWebsite(e.target.value)}
                  />
                </label>
              </div>

              {error && (
                <p role="alert" className="text-[12px] font-bold uppercase tracking-[0.1em] text-val-red">
                  {error}
                </p>
              )}

              <div className="flex flex-wrap items-center gap-4">
                <Button type="submit" size="lg" disabled={sending}>
                  {sending ? 'Sending...' : 'Send feedback'}
                </Button>
                <p className="text-[12px] text-val-muted">
                  Goes straight to the admin. Nothing you write here is public.
                </p>
              </div>
            </form>
          )}

          <p className="mt-6 border-t border-line-soft pt-5 text-[13px] leading-relaxed text-val-muted">
            Prefer email? Write to{' '}
            <a href={'mailto:' + CONTACT_EMAIL} className="break-all text-val-red hover:underline">
              {CONTACT_EMAIL}
            </a>
          </p>
        </Panel>
      </section>
    </div>
  )
}
