import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { login } from '../api/auth'
import { errorMessage } from '../lib/api'
import { Button, Field } from '../components/ui'

export default function LoginPage() {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      await login(email, password)
      navigate('/admin/maps')
    } catch (err) {
      setError(err instanceof Error && !('response' in err) ? err.message : errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="mx-auto grid max-w-5xl gap-0 px-5 py-16 lg:grid-cols-2 lg:py-24">
      <div className="relative hidden flex-col justify-between overflow-hidden border border-line bg-surface/40 p-10 lg:flex cut-tl-br">
        <div
          className="pointer-events-none absolute inset-0 opacity-80"
          style={{
            background:
              'radial-gradient(80% 60% at 0% 100%, rgba(255,70,85,0.18), transparent 65%), linear-gradient(160deg, rgba(22,33,43,0.6), transparent 60%)',
          }}
          aria-hidden
        />
        <div className="absolute inset-0 grid-lines opacity-40" aria-hidden />
        <div className="relative">
          <p className="label">Access</p>
          <h1 className="mt-5 text-5xl leading-[0.98]">
            Captains and
            <br />
            <span className="text-val-red">admins only.</span>
          </h1>
          <p className="mt-6 max-w-sm text-sm leading-relaxed text-val-muted">
            Players sign in with their Riot ID to register a team. Admins run the bracket, the veto
            and the results.
          </p>
        </div>

        <div className="relative mt-12 space-y-3 text-xs uppercase tracking-[0.2em] text-val-muted">
          <div className="flex items-center gap-3">
            <span className="h-px w-8 bg-val-red" /> One team per player, per tournament
          </div>
          <div className="flex items-center gap-3">
            <span className="h-px w-8 bg-val-red" /> Rosters lock at registration close
          </div>
        </div>
      </div>

      <div className="border border-line-soft bg-ink-2 p-8 sm:p-10">
        <p className="label">Sign in</p>
        <h2 className="mt-3 text-3xl">Welcome back</h2>

        <form onSubmit={onSubmit} className="mt-8 space-y-5">
          <Field
            label="Email"
            type="email"
            required
            autoComplete="email"
            placeholder="you@team.gg"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />

          <Field
            label="Password"
            type="password"
            required
            autoComplete="current-password"
            placeholder="password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />

          {error && (
            <p className="border-l-2 border-val-red bg-val-red/10 px-3 py-2 text-sm text-val-red">
              {error}
            </p>
          )}

          <Button type="submit" size="lg" disabled={busy} className="w-full">
            {busy ? 'Signing in...' : 'Sign in'}
          </Button>
        </form>

        <p className="mt-6 text-xs text-val-muted">
          No account yet? Registration opens with each tournament.
        </p>
      </div>
    </div>
  )
}
