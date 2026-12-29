import { useCallback, useEffect, useRef, useState } from 'react'
import { Alert, PasswordRules } from '../components/AuthShell'
import { Button, EmptyState, Field, Panel, PanelSkeleton, SectionTitle, Skeleton, SkeletonRegion } from '../components/ui'
import {
  changeProfilePassword,
  confirmEmailChange,
  getProfile,
  requestEmailChange,
  updateProfile,
} from '../api/profile'
import { session, useSession } from '../lib/session'
import { toast } from '../lib/toast'
import { useNow } from '../lib/countdown'
import { isValidRiotId } from '../lib/riotId'
import type { Profile, ProfileChange } from '../types'

const fieldLabels: Record<string, string> = {
  UserName: 'Username',
  DiscordId: 'Discord ID',
  RiotId: 'Riot ID',
  Email: 'Email',
  Password: 'Password',
}

function ChangeRow({ change }: { change: ProfileChange }) {
  const when = new Date(change.createdAt).toLocaleString()
  return (
    <li className="flex flex-wrap items-baseline gap-x-3 gap-y-1 border-b border-line-soft py-3 last:border-b-0">
      <span className="text-xs font-semibold uppercase tracking-[0.08em] text-val-white">
        {fieldLabels[change.field] ?? change.field}
      </span>
      {change.field === 'Password' ? (
        <span className="text-[13px] text-val-muted">changed</span>
      ) : (
        <span className="break-all text-[13px] text-val-muted">
          {change.oldValue ?? '-'} <span className="text-val-red">-&gt;</span> {change.newValue ?? '-'}
        </span>
      )}
      <span className="ml-auto text-xs text-val-muted/70">{when}</span>
    </li>
  )
}

export default function ProfilePage() {
  const userId = useSession()?.id
  const [loadedForUserId, setLoadedForUserId] = useState(userId)
  const [profile, setProfile] = useState<Profile | null>(null)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState('')

  const [userName, setUserName] = useState('')
  const [discordId, setDiscordId] = useState('')
  const [riotId, setRiotId] = useState('')
  const [detailsError, setDetailsError] = useState('')
  const [detailsBusy, setDetailsBusy] = useState(false)

  const [newEmail, setNewEmail] = useState('')
  const [emailCode, setEmailCode] = useState('')
  const [emailPassword, setEmailPassword] = useState('')
  const [codeSent, setCodeSent] = useState(false)
  const [resendAt, setResendAt] = useState(0)
  const [emailError, setEmailError] = useState('')
  const [emailNotice, setEmailNotice] = useState('')
  const [emailBusy, setEmailBusy] = useState(false)

  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [passwordError, setPasswordError] = useState('')
  const [passwordBusy, setPasswordBusy] = useState(false)

  if (loadedForUserId !== userId) {
    // Account switched in another tab: never show (or save) the previous
    // player's details under the new session.
    setLoadedForUserId(userId)
    setProfile(null)
    setUserName('')
    setDiscordId('')
    setRiotId('')
    setCodeSent(false)
    setLoading(true)
    // Drafts and errors belong to the previous account too.
    setNewEmail('')
    setEmailCode('')
    setEmailPassword('')
    setEmailError('')
    setEmailNotice('')
    setResendAt(0)
    setCurrentPassword('')
    setNewPassword('')
    setConfirmPassword('')
    setPasswordError('')
    setDetailsError('')
    setLoadError('')
  }

  // Latest values for applyProfile, so it can compute the next form state
  // up front instead of calling setState inside another updater (which
  // StrictMode may invoke twice).
  const latest = useRef({ profile, userName, discordId, riotId })
  useEffect(() => {
    latest.current = { profile, userName, discordId, riotId }
  })

  const applyProfile = useCallback((fresh: Profile, force = false) => {
    // A background refresh (after a password/email change) must not wipe
    // unsaved edits in the details form.
    const prev = latest.current
    const next = {
      profile: fresh,
      userName:
        force || !prev.profile || prev.userName === prev.profile.userName
          ? fresh.userName
          : prev.userName,
      discordId:
        force || !prev.profile || prev.discordId === prev.profile.discordId
          ? fresh.discordId
          : prev.discordId,
      riotId:
        force || !prev.profile || prev.riotId === prev.profile.riotId
          ? fresh.riotId
          : prev.riotId,
    }
    // Written synchronously, not only in the effect above: two calls in
    // the same tick must see each other's result, not the pre-render one.
    latest.current = next
    setUserName(next.userName)
    setDiscordId(next.discordId)
    setRiotId(next.riotId)
    setProfile(fresh)
    // The nav reads the session store, so a rename shows there straight away.
    session.updateIdentity({ userName: fresh.userName, email: fresh.email })
  }, [])

  const refresh = useCallback(async () => {
    try {
      applyProfile(await getProfile())
    } catch (err) {
      setLoadError(err instanceof Error ? err.message : 'Could not load your profile.')
    } finally {
      setLoading(false)
    }
  }, [applyProfile])

  useEffect(() => {
    let alive = true
    getProfile()
      .then((fresh) => {
        if (alive) applyProfile(fresh)
      })
      .catch((err: unknown) => {
        if (alive)
          setLoadError(err instanceof Error ? err.message : 'Could not load your profile.')
      })
      .finally(() => {
        if (alive) setLoading(false)
      })
    return () => {
      alive = false
    }
  }, [applyProfile, userId])

  async function onSaveDetails(event: React.FormEvent) {
    event.preventDefault()
    setDetailsError('')
    if (!isValidRiotId(riotId)) {
      setDetailsError('Riot ID must look like Name#1234 (name 3-16 characters, tag 3-5 letters or digits).')
      return
    }
    setDetailsBusy(true)
    try {
      const result = await updateProfile(userName.trim(), discordId.trim(), riotId.trim())
      if (result.profile) applyProfile(result.profile, true)
      toast.success(result.message)
    } catch (err) {
      setDetailsError(err instanceof Error ? err.message : 'Could not save your profile.')
    } finally {
      setDetailsBusy(false)
    }
  }

  async function onRequestEmailCode(event: React.FormEvent) {
    event.preventDefault()
    setEmailError('')
    setEmailNotice('')
    setEmailBusy(true)
    try {
      const result = await requestEmailChange(newEmail.trim(), emailPassword)
      setCodeSent(true)
      setResendAt(Date.now() + 60_000)
      setEmailNotice(result.message)
    } catch (err) {
      setEmailError(err instanceof Error ? err.message : 'Could not send the code.')
    } finally {
      setEmailBusy(false)
    }
  }

  async function onConfirmEmail(event: React.FormEvent) {
    event.preventDefault()
    setEmailError('')
    setEmailNotice('')
    setEmailBusy(true)
    try {
      const result = await confirmEmailChange(newEmail.trim(), emailCode.trim())
      if (result.profile) applyProfile(result.profile)
      setNewEmail('')
      setEmailCode('')
      setEmailPassword('')
      setCodeSent(false)
      setEmailNotice('')
      toast.success(result.message)
    } catch (err) {
      setEmailError(err instanceof Error ? err.message : 'Could not confirm the new email.')
    } finally {
      setEmailBusy(false)
    }
  }

  async function onChangePassword(event: React.FormEvent) {
    event.preventDefault()
    setPasswordError('')
    if (newPassword !== confirmPassword) {
      setPasswordError('The two passwords do not match.')
      return
    }
    setPasswordBusy(true)
    try {
      const result = await changeProfilePassword(currentPassword, newPassword)
      setCurrentPassword('')
      setNewPassword('')
      setConfirmPassword('')
      toast.success(result.message)
      // The change itself lands in the log below.
      await refresh()
    } catch (err) {
      setPasswordError(err instanceof Error ? err.message : 'Could not change the password.')
    } finally {
      setPasswordBusy(false)
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-3xl px-5 py-14">
        <SectionTitle label="Account" title="Profile" />
        <SkeletonRegion label="Loading your profile" className="mt-10 space-y-10">
          <Skeleton className="h-4 w-2/3" />
          <PanelSkeleton lines={6} className="p-6 sm:p-8" />
          <PanelSkeleton lines={3} className="p-6 sm:p-8" />
        </SkeletonRegion>
      </div>
    )
  }

  if (!profile) {
    return (
      <div className="mx-auto max-w-3xl px-5 py-14">
        <SectionTitle label="Account" title="Profile" />
        <div className="mt-8">
          <EmptyState title="Could not load your profile" hint={loadError || undefined} />
        </div>
      </div>
    )
  }

  const detailsDirty =
    userName.trim() !== profile.userName ||
    discordId.trim() !== profile.discordId ||
    riotId.trim() !== profile.riotId

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Account" title="Profile" />

      <p className="mt-6 max-w-xl text-sm leading-relaxed text-val-muted">
        Your account data, as the tournament sees it. Every change you make here is
        recorded in the log at the bottom of this page.
      </p>

      <section className="mt-10">
        <Panel className="p-6 sm:p-8">
          <h3 className="font-display text-lg font-bold uppercase tracking-[0.08em] text-val-white">
            Account details
          </h3>
          <form onSubmit={onSaveDetails} className="mt-6 space-y-5">
            <Field
              label="Username"
              required
              maxLength={50}
              autoComplete="username"
              value={userName}
              onChange={(e) => setUserName(e.target.value)}
            />
            <Field
              label="Discord ID"
              required
              maxLength={50}
              value={discordId}
              onChange={(e) => setDiscordId(e.target.value)}
            />
            <Field
              label="Riot ID"
              required
              maxLength={50}
              placeholder="Username#1234"
              value={riotId}
              onChange={(e) => setRiotId(e.target.value)}
            />
            {detailsError && <Alert>{detailsError}</Alert>}
            <Button type="submit" disabled={detailsBusy || !detailsDirty}>
              {detailsBusy ? 'Saving...' : 'Save changes'}
            </Button>
          </form>
        </Panel>
      </section>

      <section className="mt-8">
        <Panel className="p-6 sm:p-8">
          <h3 className="font-display text-lg font-bold uppercase tracking-[0.08em] text-val-white">
            Email
          </h3>
          <p className="mt-3 text-sm leading-relaxed text-val-muted">
            Current address: <span className="break-all text-val-white">{profile.email}</span>
          </p>
          <form onSubmit={codeSent ? onConfirmEmail : onRequestEmailCode} className="mt-6 space-y-5">
            <Field
              label="New email"
              type="email"
              required
              autoComplete="email"
              value={newEmail}
              onChange={(e) => {
                setNewEmail(e.target.value)
                // A code belongs to the address it was sent to; editing the
                // address starts the flow again.
                setCodeSent(false)
                setEmailCode('')
                setEmailNotice('')
              }}
            />
            {!codeSent && (
              <Field
                label="Current password"
                type="password"
                required
                autoComplete="current-password"
                value={emailPassword}
                onChange={(e) => setEmailPassword(e.target.value)}
              />
            )}
            {codeSent && (
              <label className="block">
                <span className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                  6 digit code
                </span>
                <input
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  maxLength={6}
                  required
                  placeholder="000000"
                  value={emailCode}
                  onChange={(e) => setEmailCode(e.target.value.replace(/\D/g, ''))}
                  className="mt-2 w-full border border-line bg-ink px-4 py-3 text-center text-2xl font-semibold tracking-[0.5em] tabular outline-none transition-all duration-200 placeholder:text-val-muted/40 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
                />
              </label>
            )}
            {codeSent && (
              <ResendCodeButton
                resendAt={resendAt}
                busy={emailBusy}
                onResend={() => {
                  setCodeSent(false)
                  setEmailCode('')
                  setEmailPassword('')
                  setEmailError('')
                  setEmailNotice('Enter your current password to send a new code.')
                }}
              />
            )}
            {emailError && <Alert>{emailError}</Alert>}
            {emailNotice && <Alert tone="success">{emailNotice}</Alert>}
            <Button
              type="submit"
              disabled={
                emailBusy ||
                !newEmail.trim() ||
                (codeSent ? emailCode.length !== 6 : !emailPassword)
              }
            >
              {emailBusy ? 'Working...' : codeSent ? 'Confirm new email' : 'Send confirmation code'}
            </Button>
          </form>
        </Panel>
      </section>

      <section className="mt-8">
        <Panel className="p-6 sm:p-8">
          <h3 className="font-display text-lg font-bold uppercase tracking-[0.08em] text-val-white">
            Password
          </h3>
          <p className="mt-3 text-sm leading-relaxed text-val-muted">
            Changing it signs out every other session; this one stays signed in.
          </p>
          <form onSubmit={onChangePassword} className="mt-6 space-y-5">
            <Field
              label="Current password"
              type="password"
              required
              autoComplete="current-password"
              value={currentPassword}
              onChange={(e) => setCurrentPassword(e.target.value)}
            />
            <div>
              <Field
                label="New password"
                type="password"
                required
                autoComplete="new-password"
                placeholder="At least 8 characters"
                value={newPassword}
                onChange={(e) => setNewPassword(e.target.value)}
              />
              <PasswordRules value={newPassword} />
            </div>
            <Field
              label="Confirm new password"
              type="password"
              required
              autoComplete="new-password"
              placeholder="Type it again"
              value={confirmPassword}
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
            {passwordError && <Alert>{passwordError}</Alert>}
            <Button type="submit" disabled={passwordBusy || !currentPassword || !newPassword}>
              {passwordBusy ? 'Saving...' : 'Change password'}
            </Button>
          </form>
        </Panel>
      </section>

      <section className="mt-8">
        <Panel className="p-6 sm:p-8">
          <h3 className="font-display text-lg font-bold uppercase tracking-[0.08em] text-val-white">
            Recent changes
          </h3>
          {profile.recentChanges.length === 0 ? (
            <p className="mt-4 text-sm text-val-muted">
              Nothing yet. Changes you make on this page will be listed here.
            </p>
          ) : (
            <ul className="mt-3">
              {profile.recentChanges.map((change) => (
                <ChangeRow key={change.id} change={change} />
              ))}
            </ul>
          )}
        </Panel>
      </section>
    </div>
  )
}

// Leaf on the shared 1s tick: only this button re-renders each second
// while the resend cooldown runs, not the whole profile page.
function ResendCodeButton({
  resendAt,
  busy,
  onResend,
}: {
  resendAt: number
  busy: boolean
  onResend: () => void
}) {
  const now = useNow()
  const waiting = now < resendAt
  return (
    <button
      type="button"
      disabled={busy || waiting}
      onClick={() => {
        if (!waiting) onResend()
      }}
      className="text-xs font-semibold uppercase tracking-[0.08em] text-val-red disabled:text-val-muted"
    >
      {waiting ? `Resend code in ${Math.ceil((resendAt - now) / 1000)}s` : 'Resend code'}
    </button>
  )
}
