import { useState } from 'react'
import { AuthError, addAdmin } from '../../api/auth'
import { Alert, FieldHint, PasswordRules } from '../../components/AuthShell'
import { Button, Field, SectionTitle } from '../../components/ui'

const riotPattern = /^[^#\s]{3,}#[A-Za-z0-9]{3,}$/

const empty = { userName: '', discordId: '', riotId: '', email: '', password: '' }

export default function AdminsPage() {
  const [form, setForm] = useState(empty)
  const [error, setError] = useState('')
  const [done, setDone] = useState('')
  const [busy, setBusy] = useState(false)

  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm((prev) => ({ ...prev, [key]: e.target.value }))

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setDone('')

    if (!riotPattern.test(form.riotId.trim())) {
      setError('Riot ID must look like Name#1234 (the tag needs at least 3 characters).')
      return
    }

    setBusy(true)
    try {
      const result = await addAdmin({
        userName: form.userName.trim(),
        discordId: form.discordId.trim(),
        riotId: form.riotId.trim(),
        email: form.email.trim(),
        password: form.password,
      })
      setDone(`${result.message} They get a verification email before they can sign in.`)
      setForm(empty)
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not add the admin.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Admin" title="Add an admin" />

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        <Field
          label="Username"
          required
          maxLength={50}
          placeholder="how the site knows them"
          value={form.userName}
          onChange={set('userName')}
        />

        <div className="grid gap-5 sm:grid-cols-2">
          <Field
            label="Discord ID"
            required
            maxLength={50}
            placeholder="theirname"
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
          maxLength={50}
          placeholder="them@example.com"
          value={form.email}
          onChange={set('email')}
        />

        <div>
          <Field
            label="Temporary password"
            type="password"
            required
            autoComplete="new-password"
            placeholder="They can change it later"
            value={form.password}
            onChange={set('password')}
          />
          <PasswordRules value={form.password} />
        </div>

        {error && <Alert>{error}</Alert>}
        {done && <Alert tone="success">{done}</Alert>}

        <Button type="submit" size="lg" disabled={busy}>
          {busy ? 'Adding...' : 'Add admin'}
        </Button>
      </form>
    </div>
  )
}
