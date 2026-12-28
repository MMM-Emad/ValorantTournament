import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { login } from '../api/auth'
import AuthShell, { Alert } from '../components/AuthShell'
import { Button, Field } from '../components/ui'
import { safeReturnTo } from '../lib/returnTo'

export default function LoginPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const prefill =
    (location.state as { email?: string; notice?: string; from?: string } | null) ?? null
  // Where the user was headed before the session ended or a guard sent them
  // here. GuestOnly reads the same value for the redirect that actually fires.
  const destination = safeReturnTo(location.search, location.state)

  const [email, setEmail] = useState(prefill?.email ?? '')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [notice] = useState(prefill?.notice ?? '')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    if (busy) return
    setError('')
    setBusy(true)
    try {
      const user = await login(email.trim(), password)
      navigate(destination ?? (user.role === 'Admin' ? '/admin/maps' : '/'), { replace: true })
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Login failed.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Sign in"
      title={
        <>
          Back to the
          <br />
          <span className="text-val-red">bracket.</span>
        </>
      }
    >
      <h2 className="text-3xl">Welcome back</h2>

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

        <div>
          <Field
            label="Password"
            type="password"
            required
            autoComplete="current-password"
            placeholder="Your password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
          <div className="mt-2 text-right">
            <Link
              to={destination ? `/forgot-password?from=${encodeURIComponent(destination)}` : '/forgot-password'}
              className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
            >
              Forgot password?
            </Link>
          </div>
        </div>

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy} className="w-full">
          {busy ? 'Signing in...' : 'Sign in'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        No account yet?{' '}
        <Link
          to={destination ? `/register?from=${encodeURIComponent(destination)}` : '/register'}
          className="text-val-red underline-offset-4 hover:underline">
          Create an account
        </Link>
      </p>
      <p className="mt-2 text-xs text-val-muted">
        Problem signing in?{' '}
        <Link to="/support" className="text-val-red underline-offset-4 hover:underline">
          Open a support ticket
        </Link>
      </p>
    </AuthShell>
  )
}