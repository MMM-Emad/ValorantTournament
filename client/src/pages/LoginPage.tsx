import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { login } from '../api/auth'
import { errorMessage } from '../lib/api'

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
    <div className="max-w-md">
      <p className="font-display uppercase tracking-[0.3em] text-val-red text-sm">Admin</p>
      <h1 className="mt-3 text-4xl">Sign in</h1>

      <form onSubmit={onSubmit} className="mt-8 space-y-4">
        <label className="block">
          <span className="text-xs uppercase tracking-widest text-val-muted">Email</span>
          <input
            type="email"
            required
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            className="mt-2 w-full chamfer-sm bg-surface border border-line px-4 py-3 outline-none focus:border-val-red"
          />
        </label>

        <label className="block">
          <span className="text-xs uppercase tracking-widest text-val-muted">Password</span>
          <input
            type="password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            className="mt-2 w-full chamfer-sm bg-surface border border-line px-4 py-3 outline-none focus:border-val-red"
          />
        </label>

        {error && <p className="text-sm text-val-red">{error}</p>}

        <button
          type="submit"
          disabled={busy}
          className="chamfer w-full bg-val-red px-6 py-3 font-display uppercase tracking-widest text-ink-deep hover:bg-val-red/90 disabled:opacity-50 transition-colors"
        >
          {busy ? 'Signing inâ€¦' : 'Sign in'}
        </button>
      </form>
    </div>
  )
}
