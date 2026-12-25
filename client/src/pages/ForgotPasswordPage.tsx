import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, forgotPassword } from '../api/auth'
import AuthShell, { Alert } from '../components/AuthShell'
import { Button, Field } from '../components/ui'
import { safeReturnTo } from '../lib/returnTo'

export default function ForgotPasswordPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const destination = safeReturnTo(location.search, location.state)
  const [email, setEmail] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      await forgotPassword(email.trim())
      navigate('/reset-password', {
        state: {
          email: email.trim(),
          notice: 'If that email exists, a reset code is on its way.',
          from: destination ?? undefined,
        },
      })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not send the code.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Recovery"
      title={
        <>
          Locked
          <br />
          <span className="text-val-red">out?</span>
        </>
      }
    >
      <h2 className="text-3xl">Send me a code</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          placeholder="you@example.com"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy} className="w-full">
          {busy ? 'Sending...' : 'Send reset code'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        Remembered it?{' '}
        <Link
          to={destination ? `/login?from=${encodeURIComponent(destination)}` : '/login'}
          className="text-val-red underline-offset-4 hover:underline"
        >
          Back to sign in
        </Link>
      </p>
    </AuthShell>
  )
}