import { useEffect, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, sendOtp, verifyOtp } from '../api/auth'
import AuthShell, { Alert } from '../components/AuthShell'
import { Button, Field } from '../components/ui'

export default function VerifyEmailPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const state = (location.state as { email?: string; notice?: string } | null) ?? null

  const [email, setEmail] = useState(state?.email ?? '')
  const [code, setCode] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState(state?.notice ?? '')
  const [busy, setBusy] = useState(false)
  const [cooldown, setCooldown] = useState(0)
  const timer = useRef<number | null>(null)

  useEffect(() => {
    if (cooldown <= 0) return
    timer.current = window.setTimeout(() => setCooldown((c) => c - 1), 1000)
    return () => {
      if (timer.current) window.clearTimeout(timer.current)
    }
  }, [cooldown])

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      await verifyOtp(email.trim(), code.trim())
      navigate('/login', { state: { email: email.trim(), notice: 'Email verified. You can sign in now.' } })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Verification failed.')
    } finally {
      setBusy(false)
    }
  }

  async function onResend() {
    setError('')
    try {
      await sendOtp(email.trim())
      setNotice('A new code is on its way.')
      setCooldown(45)
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not resend the code.')
    }
  }

  return (
    <AuthShell
      eyebrow="Verify"
      title={
        <>
          Check your
          <br />
          <span className="text-val-red">inbox.</span>
        </>
      }
    >
      <h2 className="text-3xl">Enter the code</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        {notice && <Alert tone="success">{notice}</Alert>}

        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          placeholder="you@example.com"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        <label className="block">
          <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">6 digit code</span>
          <input
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            required
            placeholder="000000"
            value={code}
            onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
            className="mt-2 w-full border border-line bg-ink px-4 py-3 text-center font-display text-2xl tracking-[0.5em] outline-none transition-all duration-200 placeholder:text-val-muted/40 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
          />
        </label>

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy || code.length !== 6} className="w-full">
          {busy ? 'Checking...' : 'Verify email'}
        </Button>
      </form>

      <div className="mt-6 flex items-center justify-between text-xs text-val-muted">
        <button
          type="button"
          onClick={onResend}
          disabled={cooldown > 0 || !email}
          className="uppercase tracking-[0.18em] transition-colors hover:text-val-red disabled:opacity-40"
        >
          {cooldown > 0 ? `Resend in ${cooldown}s` : 'Resend code'}
        </button>
        <Link to="/login" className="uppercase tracking-[0.18em] hover:text-val-red">
          Back to sign in
        </Link>
      </div>
    </AuthShell>
  )
}
