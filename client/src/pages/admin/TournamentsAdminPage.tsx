import { useCallback, useEffect, useState } from 'react'
import { Alert } from '../../components/AuthShell'
import { Button, EmptyState, Field, Panel, SectionTitle } from '../../components/ui'
import { formatDate } from '../../components/TournamentCard'
import {
  createTournament,
  deleteTournament,
  listTournaments,
  setTournamentStatus,
} from '../../api/tournaments'
import type { Tournament } from '../../types'

const toIso = (value: string) => (value ? new Date(value).toISOString() : '')

export default function TournamentsAdminPage() {
  const [tournaments, setTournaments] = useState<Tournament[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const [name, setName] = useState('')
  const [lowerBracket, setLowerBracket] = useState(false)
  const [openAt, setOpenAt] = useState('')
  const [closeAt, setCloseAt] = useState('')

  const refresh = useCallback(async () => {
    try {
      setTournaments(await listTournaments())
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not load tournaments.')
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void refresh()
  }, [refresh])

  async function run(action: () => Promise<unknown>, done: string) {
    setError('')
    setNotice('')
    setBusy(true)
    try {
      await action()
      setNotice(done)
      await refresh()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  async function onCreate(event: React.FormEvent) {
    event.preventDefault()
    await run(
      () =>
        createTournament({
          name: name.trim(),
          hasLowerBracket: lowerBracket,
          registrationOpenAt: toIso(openAt),
          registrationCloseAt: toIso(closeAt),
        }),
      'Tournament created.',
    )
    setName('')
    setOpenAt('')
    setCloseAt('')
  }

  return (
    <div className="mx-auto max-w-6xl px-5 py-12">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Admin</p>
      </div>
      <h1 className="mt-5 text-5xl">Tournaments</h1>

      {error && (
        <div className="mt-6">
          <Alert>{error}</Alert>
        </div>
      )}
      {notice && (
        <div className="mt-6">
          <Alert tone="success">{notice}</Alert>
        </div>
      )}

      <Panel className="mt-8 p-5">
        <form onSubmit={onCreate} className="grid gap-5 sm:grid-cols-2">
          <div className="sm:col-span-2">
            <Field
              label="Name"
              required
              maxLength={80}
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="Rift Open"
            />
          </div>

          <label className="block">
            <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">
              Registration opens
            </span>
            <input
              type="datetime-local"
              required
              value={openAt}
              onChange={(e) => setOpenAt(e.target.value)}
              className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
            />
          </label>

          <label className="block">
            <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">
              Registration closes
            </span>
            <input
              type="datetime-local"
              required
              value={closeAt}
              onChange={(e) => setCloseAt(e.target.value)}
              className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
            />
          </label>

          <label className="flex items-center gap-3 text-sm text-val-muted sm:col-span-2">
            <input
              type="checkbox"
              checked={lowerBracket}
              onChange={(e) => setLowerBracket(e.target.checked)}
              className="h-4 w-4 accent-[var(--color-val-red)]"
            />
            Double elimination
          </label>

          <div className="sm:col-span-2">
            <Button type="submit" disabled={busy}>
              Create tournament
            </Button>
          </div>
        </form>
      </Panel>

      <section className="mt-12">
        <SectionTitle label="All" title="Every tournament" />

        {loading ? (
          <EmptyState title="Loading" hint="Fetching the tournaments." />
        ) : tournaments.length === 0 ? (
          <EmptyState title="None yet" hint="Create the first one above." />
        ) : (
          <div className="mt-4 space-y-3">
            {tournaments.map((t) => (
              <Panel key={t.id} className="flex flex-wrap items-center justify-between gap-4 p-5">
                <div>
                  <p className="font-display text-xl">{t.name}</p>
                  <p className="mt-1 text-xs uppercase tracking-[0.18em] text-val-muted">
                    {t.status} - {t.teamCount} teams - closes {formatDate(t.registrationCloseAt)}
                  </p>
                </div>
                <div className="flex flex-wrap gap-2">
                  {(['Draft', 'Registration', 'Running', 'Finished'] as const)
                    .filter((s) => s !== t.status)
                    .map((s) => (
                      <Button
                        key={s}
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={() =>
                          run(() => setTournamentStatus(t.id, s), `Status set to ${s}.`)
                        }
                      >
                        {s}
                      </Button>
                    ))}
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => deleteTournament(t.id), 'Tournament deleted.')}
                  >
                    Delete
                  </Button>
                </div>
              </Panel>
            ))}
          </div>
        )}
      </section>
    </div>
  )
}