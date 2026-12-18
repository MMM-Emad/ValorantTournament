import { useState, type FormEvent } from 'react'
import { sendFeedback } from '../api/feedback'
import { Alert } from './AuthShell'
import { Button, Field } from './ui'
import { errorMessage } from '../lib/api'

export default function FeedbackForm() {
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [message, setMessage] = useState('')
  const [website, setWebsite] = useState('')
  const [error, setError] = useState('')
  const [sending, setSending] = useState(false)
  const [sent, setSent] = useState(false)

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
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

  if (sent) {
    return (
      <div>
        <Alert tone="success">Thanks, your feedback is in. We read every message.</Alert>
        <div className="mt-5">
          <Button variant="ghost" size="sm" onClick={() => setSent(false)}>
            Send another
          </Button>
        </div>
      </div>
    )
  }

  return (
    <form onSubmit={onSubmit} noValidate className="grid gap-5">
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
  )
}
