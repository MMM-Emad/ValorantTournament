import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, register } from '../api/auth'
import AuthShell, { Alert, FieldHint, PasswordRules } from '../components/AuthShell'
import { Button, Field } from '../components/ui'
import { safeReturnTo } from '../lib/returnTo'
import { isValidRiotId } from '../lib/riotId'


export default function RegisterPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const destination = safeReturnTo(location.search, location.state)
  const [form, setForm] = useState({
    userName: '',
    discordId: '',
    riotId: '',
    email: '',
    password: '',
    confirm: '',
  })
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm((prev) => ({ ...prev, [key]: e.target.value }))

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    if (busy) return
    setError('')

    if (!isValidRiotId(form.riotId)) {
      setError('Riot ID must look like Name#1234 (name 3-16 characters, tag 3-5 letters or digits).')
      return
    }
    if (form.password !== form.confirm) {
      setError('The two passwords do not match.')
      return
    }

    setBusy(true)
    try {
      const user = await register({
        userName: form.userName.trim(),
        discordId: form.discordId.trim(),
        riotId: form.riotId.trim(),
        email: form.email.trim(),
        password: form.password,
      })
      navigate(destination ?? (user.role === 'Admin' ? '/admin/maps' : '/'), { replace: true })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Registration failed.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Player account"
      title={
        <>
          Create your
          <br />
          <span className="text-val-red">account.</span>
        </>
      }
    >
      <h2 className="text-3xl">Register</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        <Field
          label="Username"
          required
          maxLength={50}
          autoComplete="username"
          placeholder="how the site knows you"
          value={form.userName}
          onChange={set('userName')}
        />

        <div className="grid gap-5 sm:grid-cols-2">
          <Field
            label="Discord ID"
            required
            maxLength={50}
            placeholder="yourname"
            value={form.discordId}
            onChange={set('discordId')}
          />
          <div>
            <Field
              label="Riot ID"
              required
              maxLength={50}
              placeholder="Player#1234"
              value={form.riotId}
              onChange={set('riotId')}
            />
            <FieldHint>Exactly as it shows in game, including the #tag.</FieldHint>
          </div>
        </div>

        <Field
          label="Email"
          type="email"
          required
          maxLength={256}
          autoComplete="email"
          placeholder="you@example.com"
          value={form.email}
          onChange={set('email')}
        />

        <div>
          <Field
            label="Password"
            type="password"
            required
            autoComplete="new-password"
            placeholder="At least 8 characters"
            value={form.password}
            onChange={set('password')}
          />
          <PasswordRules value={form.password} />
        </div>

        <Field
          label="Confirm password"
          type="password"
          required
          autoComplete="new-password"
          placeholder="Type it again"
          value={form.confirm}
          onChange={set('confirm')}
        />

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy} className="w-full">
          {busy ? 'Creating account...' : 'Create account'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        Already registered?{' '}
        <Link
          to={destination ? `/login?from=${encodeURIComponent(destination)}` : '/login'}
          className="text-val-red underline-offset-4 hover:underline"
        >
          Sign in
        </Link>
      </p>
      <p className="mt-2 text-xs text-val-muted">
        Problem creating your account?{' '}
        <Link to="/support" className="text-val-red underline-offset-4 hover:underline">
          Open a support ticket
        </Link>
      </p>
    </AuthShell>
  )
}