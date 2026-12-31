import { useCallback, useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Alert } from '../../components/AuthShell'
import { Button, EmptyState, Field, Panel, PanelSkeleton, SectionTitle, Skeleton, SkeletonRegion } from '../../components/ui'
import { formatDate } from '../../components/TournamentCard'
import {
  createTournament,
  deleteTournament,
  listManagedTournaments,
  listTournaments,
  setTournamentStatus,
  updateTournament,
  uploadTournamentBanner,
} from '../../api/tournaments'
import {
  addTournamentAdmin,
  listTournamentAdmins,
  removeTournamentAdmin,
} from '../../api/tournamentAdmins'
import { useAdminScope } from '../../lib/adminScope'
import { imageSizeError } from '../../lib/imageUpload'
import { useSession } from '../../lib/session'
import { toast } from '../../lib/toast'
import type { Tournament, TournamentAdmin, TournamentStatus } from '../../types'

const toIso = (value: string) => (value ? new Date(value).toISOString() : '')

// ISO from the API into the local value a datetime-local input wants.
const toLocalInput = (iso: string) => {
  const date = new Date(iso)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`
}

// Mirrors the transition table in TournamentService.SetStatusAsync, so the page never offers a
// move the API will refuse. Registration comes back only as the undo for closing it too early,
// and only until the draw: after that the entry list is frozen.
const STATUS_MOVES: Record<TournamentStatus, TournamentStatus[]> = {
  Draft: ['Registration'],
  Registration: ['Running'],
  Running: ['Registration', 'Finished'],
  Finished: ['Running'],
}

function nextStatuses(tournament: Tournament): TournamentStatus[] {
  // A status the page does not know about must not take it down: offering no moves is the safe
  // answer, and the row still shows what the API says.
  const moves = STATUS_MOVES[tournament.status] ?? []

  return moves.filter(
    (status) => status !== 'Registration' || !tournament.bracketGeneratedAt,
  )
}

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
  const [error, setError] = useState('')
  return (
    <div className="flex items-center gap-3">
      <div className="h-14 w-40 shrink-0 overflow-hidden border border-line bg-ink-2">
        {previewUrl ? (
          <img src={previewUrl} alt="" className="h-full w-full object-cover" />
        ) : (
          <span className="flex h-full w-full items-center justify-center text-xs uppercase tracking-[0.08em] text-val-muted/60">
            No banner
          </span>
        )}
      </div>

      <div className="min-w-0">
        <label
          className={[
            'inline-flex h-[38px] cursor-pointer items-center justify-center whitespace-nowrap px-4 text-xs font-semibold uppercase tracking-[0.08em] cut-btn text-val-white',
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
              if (!picked) return
              // Same pick-time ceiling as the screenshot forms: this
              // picker had no size check at all, so a huge banner went
              // straight to decode/upload. Compression and the final
              // 2 MB upload check happen in compressBanner.
              const sizeError = imageSizeError(picked)
              if (sizeError) {
                setError(sizeError)
                return
              }
              setError('')
              onPick(picked)
            }}
          />
        </label>
        {fileName && (
          <p className="mt-2 max-w-[220px] truncate text-xs text-val-muted">{fileName}</p>
        )}
        {error && <p className="mt-2 max-w-[260px] text-xs text-val-red">{error}</p>}
      </div>
    </div>
  )
}

export default function TournamentsAdminPage() {
  const queryClient = useQueryClient()
  const [tournaments, setTournaments] = useState<Tournament[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const [name, setName] = useState('')
  const [lowerBracket, setLowerBracket] = useState(false)
  const [openAt, setOpenAt] = useState('')
  const [closeAt, setCloseAt] = useState('')
  const [rules, setRules] = useState('')
  const [discordInvite, setDiscordInvite] = useState('')
  const [bannerFile, setBannerFile] = useState<File | null>(null)
  const [bannerPreview, setBannerPreview] = useState<string | null>(null)

  const { isMainAdmin } = useAdminScope()
  const userId = useSession()?.id
  const [adminsFor, setAdminsFor] = useState<number | null>(null)
  const [admins, setAdmins] = useState<TournamentAdmin[] | null>(null)
  const [adminEmail, setAdminEmail] = useState('')
  const [adminsError, setAdminsError] = useState('')
  const [editing, setEditing] = useState<Tournament | null>(null)
  const [editName, setEditName] = useState('')
  const [editOpenAt, setEditOpenAt] = useState('')
  const [editCloseAt, setEditCloseAt] = useState('')
  const [editLower, setEditLower] = useState(false)
  const [editRules, setEditRules] = useState('')
  const [editDiscordInvite, setEditDiscordInvite] = useState('')
  const [editRulesLocked, setEditRulesLocked] = useState(false)

  // This page fetches outside React Query, but home/tournaments cache
  // the public list and the tournament page caches the detail, bracket,
  // team list and my-team state (status/registrationOpen ride on it).
  // A create/edit/status/banner/delete/admin change here must mark
  // those prefixes stale, or going back shows the pre-action copy for
  // the rest of staleTime. No id (a create whose response carried none)
  // falls back to the unscoped bracket/team prefixes — ['bracket',
  // undefined] would prefix-match nothing.
  const invalidateTournamentCaches = (tournamentId?: number) =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['tournaments', 'all'] }),
      queryClient.invalidateQueries({ queryKey: ['tournament'] }),
      queryClient.invalidateQueries({
        queryKey: tournamentId === undefined ? ['bracket'] : ['bracket', tournamentId],
      }),
      queryClient.invalidateQueries({
        queryKey:
          tournamentId === undefined
            ? ['tournament-teams']
            : ['tournament-teams', tournamentId],
      }),
      queryClient.invalidateQueries({ queryKey: ['my-teams'] }),
    ])

  const adminsSeq = useRef(0)
  const loadAdmins = useCallback(async (tournamentId: number) => {
    const seq = ++adminsSeq.current
    setAdminsError('')
    try {
      const result = await listTournamentAdmins(tournamentId)
      if (seq !== adminsSeq.current) return
      setAdmins(result?.admins ?? [])
    } catch (err) {
      if (seq !== adminsSeq.current) return
      setAdmins(null)
      setAdminsError(err instanceof Error ? err.message : 'Could not load the admins.')
    }
  }, [])

  const openAdmins = (tournamentId: number) => {
    // A half-typed email for one tournament must not ride over to the
    // next tournament's panel.
    setAdminEmail('')
    setAdminsError('')
    if (adminsFor === tournamentId) {
      setAdminsFor(null)
      return
    }
    setAdminsFor(tournamentId)
    setAdmins(null)
    void loadAdmins(tournamentId)
  }

  async function addAdminByEmail(event: React.FormEvent, tournamentId: number) {
    event.preventDefault()
    setAdminsError('')
    setBusy(true)
    try {
      const result = await addTournamentAdmin(tournamentId, adminEmail)
      toast.success(result?.message ?? 'Tournament admin added.')
      setAdminEmail('')
      // Who runs it decides what the cached detail/bracket/team copies
      // may show; drop them rather than serve the old admin set's view.
      await invalidateTournamentCaches(tournamentId)
      await loadAdmins(tournamentId)
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Could not add the admin.')
    } finally {
      setBusy(false)
    }
  }

  async function dropAdmin(tournamentId: number, userId: string, userName: string) {
    if (!window.confirm(`Remove ${userName} as a tournament admin? They lose access to this tournament's admin pages and tickets right away.`))
      return
    setAdminsError('')
    setBusy(true)
    try {
      const result = await removeTournamentAdmin(tournamentId, userId)
      toast.success(result?.message ?? 'Tournament admin removed.')
      await invalidateTournamentCaches(tournamentId)
      await loadAdmins(tournamentId)
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Could not remove the admin.')
    } finally {
      setBusy(false)
    }
  }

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
  }, [isMainAdmin])

  const [loadedForUserId, setLoadedForUserId] = useState(userId)
  if (loadedForUserId !== userId) {
    setLoadedForUserId(userId)
    setTournaments([])
    setLoading(true)
  }
  useEffect(() => {
    void refresh()
  }, [refresh, userId])

  async function run(
    action: () => Promise<unknown>,
    done: string,
    tournamentId: number,
  ): Promise<boolean> {
    setError('')
    setBusy(true)
    try {
      await action()
      toast.success(done)
      await invalidateTournamentCaches(tournamentId)
      await refresh()
      return true
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'That did not work.')
      return false
    } finally {
      setBusy(false)
    }
  }

  function openEdit(tournament: Tournament) {
    if (editing?.id === tournament.id) {
      setEditing(null)
      return
    }
    setEditing(tournament)
    setEditName(tournament.name)
    setEditOpenAt(toLocalInput(tournament.registrationOpenAt))
    setEditCloseAt(toLocalInput(tournament.registrationCloseAt))
    setEditLower(tournament.hasLowerBracket)
    setEditRules(tournament.rules ?? '')
    setEditDiscordInvite(tournament.discordInviteUrl ?? '')
    // Mirrors the server lock at the moment the form opens; if registration
    // closes while it sits open, the server refuses with the reason.
    setEditRulesLocked(
      !(
        tournament.status === 'Draft' ||
        (tournament.status === 'Registration' &&
          !tournament.bracketGeneratedAt &&
          Date.now() < new Date(tournament.registrationCloseAt).getTime())
      ),
    )
  }

  async function onEdit(event: React.FormEvent) {
    event.preventDefault()
    if (!editing) return
    const saved = await run(
      () =>
        updateTournament(editing.id, {
          name: editName.trim(),
          hasLowerBracket: editLower,
          registrationOpenAt: toIso(editOpenAt),
          registrationCloseAt: toIso(editCloseAt),
          // "" clears the rules server-side; null means "unchanged", so
          // clearing the box used to keep the old text silently. Send
          // null only when the text is untouched (also keeps a locked
          // tournament's other edits working).
          rules:
            editRules.trim() === (editing.rules ?? '').trim()
              ? null
              : editRules.trim(),
          discordInviteUrl: editDiscordInvite.trim(),
        }),
      'Tournament updated.',
      editing.id,
    )
    if (saved) setEditing(null)
  }

  async function onCreate(event: React.FormEvent) {
    event.preventDefault()
    const picked = bannerFile
    setError('')
    setBusy(true)
    try {
      const created = await createTournament({
        name: name.trim(),
        hasLowerBracket: lowerBracket,
        registrationOpenAt: toIso(openAt),
        registrationCloseAt: toIso(closeAt),
        rules: rules.trim() || null,
        discordInviteUrl: discordInvite.trim() || null,
      })
      // The banner needs the tournament id, so it goes up right after the
      // create, in its own try: a failed banner must not hide a tournament
      // that now exists (the retry would only say the name is taken).
      let bannerFailed = ''
      if (created && picked) {
        try {
          await uploadTournamentBanner(created.id, picked)
        } catch (err) {
          bannerFailed = err instanceof Error ? err.message : 'the upload failed'
        }
      }
      // Created (banner or not): the public list and any cached
      // not-found detail for the new slug are stale now.
      await invalidateTournamentCaches(created?.id)
      await refresh()
      if (bannerFailed) {
        toast.error(`Tournament created, but the banner failed: ${bannerFailed}`)
      } else {
        toast.success(picked ? 'Tournament created with its banner.' : 'Tournament created.')
      }
      setName('')
      setLowerBracket(false)
      setRules('')
      setDiscordInvite('')
      setOpenAt('')
      setCloseAt('')
      setBannerFile(null)
    } catch (err) {
      // Nothing was created: keep every field, rules included, for the retry.
      toast.error(err instanceof Error ? err.message : 'That did not work.')
    } finally {
      setBusy(false)
    }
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
      {isMainAdmin && (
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
            <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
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
            <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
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

          <label className="block sm:col-span-2">
            <span className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
              Rules
            </span>
            <textarea
              value={rules}
              onChange={(e) => setRules(e.target.value)}
              rows={6}
              maxLength={10000}
              placeholder="One rule per line. Plain text only; editable until registration closes."
              className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none placeholder:text-val-muted/50 focus:border-val-red"
            />
          </label>

          <div className="sm:col-span-2">
            <Field
              label="Discord invite (optional)"
              maxLength={200}
              value={discordInvite}
              onChange={(e) => setDiscordInvite(e.target.value)}
              placeholder="discord.gg/your-server"
            />
          </div>

          <div className="sm:col-span-2">
            <span className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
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
            <p className="mt-2 text-xs text-val-muted">png, jpg or webp, up to 20 MB (compressed before upload).</p>
          </div>

          <div className="sm:col-span-2">
            <Button type="submit" disabled={busy}>
              Create tournament
            </Button>
          </div>
        </form>
      </Panel>
      )}

      <section className="mt-12">
        <SectionTitle label="All" title="Every tournament" />

        {loading ? (
          <SkeletonRegion label="Loading tournaments" className="mt-4 space-y-3">
            <PanelSkeleton lines={2} className="p-5" />
            <PanelSkeleton lines={2} className="p-5" />
            <PanelSkeleton lines={2} className="p-5" />
          </SkeletonRegion>
        ) : tournaments.length === 0 ? (
          <EmptyState title="None yet" hint="Create the first one above." />
        ) : (
          <div className="mt-4 space-y-3">
            {tournaments.map((t) => (
              <Panel key={t.id} className="flex flex-wrap items-center justify-between gap-4 p-5">
                <div className="sm:min-w-0 sm:flex-1">
                  <p className="text-xl font-semibold">{t.name}</p>
                  <p className="mt-1 text-xs uppercase text-val-muted">
                    {t.status} - {t.teamCount} teams - closes {formatDate(t.registrationCloseAt)}
                  </p>
                </div>
                <BannerPicker
                  label={t.bannerUrl ? 'Replace banner' : 'Add banner'}
                  previewUrl={t.bannerUrl}
                  disabled={busy || t.status === 'Finished'}
                  onPick={(file) => run(() => uploadTournamentBanner(t.id, file), 'Banner saved.', t.id)}
                />
                <div className="flex flex-wrap gap-2">
                  {nextStatuses(t)
                    .map((s) => (
                      <Button
                        key={s}
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={() => {
                          // Every status move on a live tournament is
                          // confirmed: each one locks or unlocks play,
                          // registration or results for real players.
                          if (
                            !window.confirm(
                              s === 'Finished'
                                ? `Mark ${t.name} as Finished? Results, veto, withdrawals and the banner lock. The server refuses while matches are still open.`
                                : `Move ${t.name} from ${t.status} to ${s}?`,
                            )
                          )
                            return
                          run(() => setTournamentStatus(t.id, s), `Status set to ${s}.`, t.id)
                        }}
                      >
                        {s}
                      </Button>
                    ))}
                  {t.status !== 'Finished' && (
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy}
                      onClick={() => openEdit(t)}
                    >
                      Edit
                    </Button>
                  )}
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => void openAdmins(t.id)}
                  >
                    Admins
                  </Button>
                  {isMainAdmin && t.status !== 'Running' && (
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy}
                      onClick={() => {
                        if (window.confirm(`Delete ${t.name}? This removes its teams, bracket and chat.`)) {
                          void run(() => deleteTournament(t.id), 'Tournament deleted.', t.id)
                        }
                      }}
                    >
                      Delete
                    </Button>
                  )}
                </div>

                {editing?.id === t.id && (
                  <form
                    key={t.id}
                    onSubmit={(e) => void onEdit(e)}
                    className="grid w-full gap-4 border-t border-line pt-4 sm:grid-cols-2"
                  >
                    <div className="sm:col-span-2">
                      <Field
                        label="Name"
                        required
                        maxLength={80}
                        value={editName}
                        onChange={(e) => setEditName(e.target.value)}
                      />
                    </div>
                    <label className="block">
                      <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                        Registration opens
                      </span>
                      <input
                        type="datetime-local"
                        required
                        value={editOpenAt}
                        onChange={(e) => setEditOpenAt(e.target.value)}
                        className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
                      />
                    </label>
                    <label className="block">
                      <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                        Registration closes
                      </span>
                      <input
                        type="datetime-local"
                        required
                        value={editCloseAt}
                        onChange={(e) => setEditCloseAt(e.target.value)}
                        className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red"
                      />
                    </label>
                    <label className="flex items-center gap-3 text-sm text-val-muted sm:col-span-2">
                      <input
                        type="checkbox"
                        checked={editLower}
                        onChange={(e) => setEditLower(e.target.checked)}
                        className="h-4 w-4 accent-[var(--color-val-red)]"
                      />
                      Double elimination
                    </label>
                    <label className="block sm:col-span-2">
                      <span className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                        Rules
                      </span>
                      <textarea
                        value={editRules}
                        onChange={(e) => setEditRules(e.target.value)}
                        rows={6}
                        maxLength={10000}
                        disabled={editRulesLocked}
                        className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none focus:border-val-red disabled:opacity-50"
                      />
                      {editRulesLocked && (
                        <span className="mt-1 block text-xs text-val-muted">
                          Rules are locked: registration has closed.
                        </span>
                      )}
                    </label>
                    <div className="sm:col-span-2">
                      <Field
                        label="Discord invite (optional)"
                        maxLength={200}
                        value={editDiscordInvite}
                        onChange={(e) => setEditDiscordInvite(e.target.value)}
                        placeholder="discord.gg/your-server"
                      />
                    </div>
                    <div className="flex gap-2 sm:col-span-2">
                      <Button type="submit" size="sm" disabled={busy}>
                        Save changes
                      </Button>
                      <Button
                        type="button"
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={() => setEditing(null)}
                      >
                        Cancel
                      </Button>
                    </div>
                    <p className="text-xs text-val-muted sm:col-span-2">
                      Dates and format lock once the bracket is drawn or the tournament
                      starts, and the rules lock when registration closes; the Discord
                      invite stays editable. The server refuses locked edits with the reason.
                    </p>
                  </form>
                )}

                {adminsFor === t.id && (
                  <div className="w-full border-t border-line pt-4">
                    <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                      Admins of this tournament
                    </p>

                    {adminsError && (
                      <p className="mt-2 text-sm text-val-red">
                        {adminsError}{' '}
                        <button
                          type="button"
                          onClick={() => void loadAdmins(t.id)}
                          className="text-xs font-semibold uppercase tracking-[0.08em] hover:underline"
                        >
                          Retry
                        </button>
                      </p>
                    )}

                    {admins === null && !adminsError ? (
                      <SkeletonRegion label="Loading tournament admins" className="mt-3 space-y-2">
                        <Skeleton className="h-3.5 w-1/2" />
                        <Skeleton className="h-3.5 w-1/3" />
                      </SkeletonRegion>
                    ) : admins === null || admins.length === 0 ? (
                      <p className="mt-2 text-sm text-val-muted">Nobody yet.</p>
                    ) : (
                      <ul className="mt-3 space-y-2">
                        {admins.map((a) => (
                          <li key={a.userId} className="flex flex-wrap items-center gap-3 text-sm">
                            <span className="text-val-white">{a.userName}</span>
                            <span className="text-val-muted">{a.email}</span>
                            <span className="text-xs text-val-muted/70">
                              added by {a.addedByName} on {formatDate(a.addedAt)}
                            </span>
                            {isMainAdmin && (
                              <button
                                type="button"
                                disabled={busy}
                                onClick={() => void dropAdmin(t.id, a.userId, a.userName)}
                                className="ml-auto text-xs font-semibold uppercase tracking-[0.08em] text-val-red"
                              >
                                Remove
                              </button>
                            )}
                          </li>
                        ))}
                      </ul>
                    )}

                    {isMainAdmin && (
                      <form
                        onSubmit={(e) => void addAdminByEmail(e, t.id)}
                        className="mt-4 flex flex-wrap items-end gap-3"
                      >
                        <div className="min-w-[220px] flex-1">
                          <Field
                            label="Add by email"
                            type="email"
                            required
                            value={adminEmail}
                            onChange={(e) => setAdminEmail(e.target.value)}
                            placeholder="them@example.com"
                          />
                        </div>
                        <Button type="submit" size="sm" disabled={busy}>
                          Add admin
                        </Button>
                      </form>
                    )}
                  </div>
                )}
              </Panel>
            ))}
          </div>
        )}
      </section>
    </div>
  )
}