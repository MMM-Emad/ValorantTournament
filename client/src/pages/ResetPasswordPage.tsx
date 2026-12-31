import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, resetPassword } from '../api/auth'
import AuthShell, { Alert, PasswordRules } from '../components/AuthShell'
import { Button, Field } from '../components/ui'
import { session } from '../lib/session'
import { safeReturnTo } from '../lib/returnTo'

export default function ResetPasswordPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const state =
    (location.state as { email?: string; notice?: string; from?: string } | null) ?? null

  // Same sanitised destination the submit path uses: state.from is
  // caller-supplied, so the back link must not carry it raw into ?from=.
  const destination = safeReturnTo(location.search, state)

  const [email, setEmail] = useState(state?.email ?? '')
  const [code, setCode] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    if (password !== confirm) {
      setError('The two passwords do not match.')
      return
    }
    setBusy(true)
    try {
      await resetPassword(email.trim(), code.trim(), password)
      session.clear()
      navigate(destination ? `/login?from=${encodeURIComponent(destination)}` : '/login', {
        state: { email: email.trim(), notice: 'Password changed. Sign in with the new one.' },
      })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not reset the password.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Recovery"
      title={
        <>
          New password,
          <br />
          <span className="text-val-red">same account.</span>
        </>
      }
    >
      <h2 className="text-3xl">Set a new one</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        {state?.notice && <Alert tone="success">{state.notice}</Alert>}

        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        <label className="block">
          <span className="text-xs uppercase tracking-[0.08em] text-val-muted">6 digit code</span>
          <input
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            required
            placeholder="000000"
            value={code}
            onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
            className="mt-2 w-full border border-line bg-ink px-4 py-3 text-center text-2xl font-semibold tracking-[0.5em] tabular outline-none transition-all duration-200 placeholder:text-val-muted/40 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
          />
        </label>

        <div>
          <Field
            label="New password"
            type="password"
            required
            autoComplete="new-password"
            placeholder="At least 8 characters"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
          <PasswordRules value={password} />
        </div>

        <Field
          label="Confirm new password"
          type="password"
          required
          autoComplete="new-password"
          placeholder="Type it again"
          value={confirm}
          onChange={(e) => setConfirm(e.target.value)}
        />

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={
            busy ||
            code.length !== 6 ||
            password.length < 8 ||
            !/[a-z]/.test(password) ||
            !/[A-Z]/.test(password) ||
            !/\d/.test(password) ||
            !/[^A-Za-z0-9]/.test(password) ||
            password !== confirm
          } className="w-full">
          {busy ? 'Saving...' : 'Change password'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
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