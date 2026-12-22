import { useCallback, useEffect, useState } from 'react'
import { Alert } from '../../components/AuthShell'
import { Button, EmptyState, Field, Panel, SectionTitle } from '../../components/ui'
import { formatDate } from '../../components/TournamentCard'
import {
  createTournament,
  deleteTournament,
  listTournaments,
  setTournamentStatus,
  uploadTournamentBanner,
} from '../../api/tournaments'
import type { Tournament } from '../../types'

const toIso = (value: string) => (value ? new Date(value).toISOString() : '')

// One picker for the create form and for every row: a preview plus a button that opens the
// file dialog. The input is hidden and cleared after each pick so the same file can be
// chosen twice in a row.
function BannerPicker({
  label,
  previewUrl,
  fileName,
  disabled,
  onPick,
}: {
  label: string
  previewUrl: string | null
  fileName?: string
  disabled?: boolean
  onPick: (file: File) => void
}) {
  return (
    <div className="flex items-center gap-3">
      <div className="h-14 w-40 shrink-0 overflow-hidden border border-line bg-ink-2">
        {previewUrl ? (
          <img src={previewUrl} alt="" className="h-full w-full object-cover" />
        ) : (
          <span className="flex h-full w-full items-center justify-center text-[10px] uppercase tracking-[0.16em] text-val-muted/60">
            No banner
          </span>
        )}
      </div>

      <div className="min-w-0">
        <label
          className={[
            'inline-flex h-[38px] cursor-pointer items-center justify-center whitespace-nowrap px-4 font-display text-[12px] font-bold uppercase tracking-[0.12em] cut-btn text-val-white',
            'shadow-[inset_0_0_0_1px_rgba(255,255,255,0.12)] transition-colors duration-200 hover:text-val-red hover:shadow-[inset_0_0_0_1px_var(--color-val-red)]',
            disabled ? 'pointer-events-none opacity-40' : '',
          ].join(' ')}
        >
          {label}
          <input
            type="file"
            accept="image/png,image/jpeg,image/webp"
            className="hidden"
            disabled={disabled}
            onChange={(e) => {
              const picked = e.target.files?.[0]
              e.target.value = ''
              if (picked) onPick(picked)
            }}
          />
        </label>
        {fileName && (
          <p className="mt-2 max-w-[220px] truncate text-[12px] text-val-muted">{fileName}</p>
        )}
      </div>
    </div>
  )
}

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
  const [bannerFile, setBannerFile] = useState<File | null>(null)
  const [bannerPreview, setBannerPreview] = useState<string | null>(null)

  // The preview is a local blob URL; revoke it whenever the picked file changes.
  useEffect(() => {
    if (!bannerFile) {
      setBannerPreview(null)
      return
    }
    const url = URL.createObjectURL(bannerFile)
    setBannerPreview(url)
    return () => URL.revokeObjectURL(url)
  }, [bannerFile])

  const refresh = useCallback(async () => {
    try {
      // A main admin gets every tournament; a tournament admin gets only their own,
      // and the server is what decides that.
      setTournaments(isMainAdmin ? await listTournaments() : await listManagedTournaments())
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
    const picked = bannerFile

    await run(async () => {
      const created = await createTournament({
        name: name.trim(),
        hasLowerBracket: lowerBracket,
        registrationOpenAt: toIso(openAt),
        registrationCloseAt: toIso(closeAt),
      })
      // The banner needs the tournament id, so it goes up right after the create.
      if (created && picked) await uploadTournamentBanner(created.id, picked)
    }, picked ? 'Tournament created with its banner.' : 'Tournament created.')

    setName('')
    setOpenAt('')
    setCloseAt('')
    setBannerFile(null)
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
            <span className="text-[12px] uppercase tracking-[0.22em] text-val-muted">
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
            <span className="text-[12px] uppercase tracking-[0.22em] text-val-muted">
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
            <span className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">
              Banner
            </span>
            <div className="mt-2">
              <BannerPicker
                label={bannerFile ? 'Change banner' : 'Choose banner'}
                previewUrl={bannerPreview}
                fileName={bannerFile?.name}
                disabled={busy}
                onPick={setBannerFile}
              />
            </div>
            <p className="mt-2 text-[12px] text-val-muted">png, jpg or webp, up to 5 MB.</p>
          </div>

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
                <div className="sm:min-w-0 sm:flex-1">
                  <p className="font-display text-xl">{t.name}</p>
                  <p className="mt-1 text-xs uppercase text-val-muted">
                    {t.status} - {t.teamCount} teams - closes {formatDate(t.registrationCloseAt)}
                  </p>
                </div>
                <BannerPicker
                  label={t.bannerUrl ? 'Replace banner' : 'Add banner'}
                  previewUrl={t.bannerUrl}
                  disabled={busy}
                  onPick={(file) => run(() => uploadTournamentBanner(t.id, file), 'Banner saved.')}
                />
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