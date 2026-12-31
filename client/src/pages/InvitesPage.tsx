import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { Alert } from '../components/AuthShell'
import { INVITES_CHANGED } from '../components/Layout'
import { formatDate } from '../components/TournamentCard'
import { Button, Chip, EmptyState, Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import { acceptInvite, cancelInvite, declineInvite, listMyInvites } from '../api/teams'
import { useSession } from '../lib/session'
import { toast } from '../lib/toast'
import type { Invite } from '../types'

type Incoming = {
  invite: Invite
  captain: string | null
}

type Sent = {
  teamId: number
  teamName: string
  tournamentName: string
  invites: Invite[]
}

export default function InvitesPage() {
  const queryClient = useQueryClient()
  const user = useSession()

  const [incoming, setIncoming] = useState<Incoming[]>([])
  const [sent, setSent] = useState<Sent[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const refresh = useCallback(async () => {
    if (!user?.id) return false
    try {
      // One request carries both directions: invites in, and invites out
      // of the teams this player captains.
      const { invites, sentInvites } = await listMyInvites()
      const live = (invite: Invite) =>
        invite.status === 'Pending' && new Date(invite.expiresAt) > new Date()

      setIncoming(
        invites.filter(live).map((invite) => ({ invite, captain: invite.captainUserName })),
      )

      const groups = new Map<number, Sent>()
      for (const invite of sentInvites.filter(live)) {
        const group = groups.get(invite.teamId) ?? {
          teamId: invite.teamId,
          teamName: invite.teamName,
          tournamentName: invite.tournamentName,
          invites: [],
        }
        group.invites.push(invite)
        groups.set(invite.teamId, group)
      }
      setSent([...groups.values()])
      setError('')
      return true
    } catch (err) {
      setError(
        (err instanceof Error ? err.message : 'Could not load your invites.') +
          ' The list below may be out of date.',
      )
      return false
    } finally {
      setLoading(false)
    }
  }, [user?.id])

  useEffect(() => {
    void refresh()
  }, [refresh])

  async function run(action: () => Promise<unknown>, done: string, tournamentId: number) {
    setError('')
    setBusy(true)
    try {
      await action()
      toast.success(done)
      // Accepting joins a team; declining/cancelling frees the seat an
      // invite was holding. The tournament page caches my-team state,
      // its team list (member counts, invite slots) and counts, and
      // the lists cache the team count — this page fetches outside
      // React Query, so mark those prefixes stale or going back shows
      // the pre-answer copy within staleTime. The bracket carries no
      // roster, so it is left alone.
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['my-teams'] }),
        queryClient.invalidateQueries({ queryKey: ['tournament-teams', tournamentId] }),
        queryClient.invalidateQueries({ queryKey: ['tournament'] }),
        queryClient.invalidateQueries({ queryKey: ['tournaments', 'all'] }),
      ])
      await refresh()
      window.dispatchEvent(new Event(INVITES_CHANGED))
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  if (loading) {
    return (
      <div className="mx-auto max-w-5xl px-5 py-14">
        <SectionTitle label="Your team" title="Invites" />
        <SkeletonRegion label="Loading your invites" className="mt-10 space-y-3">
          <PanelSkeleton lines={2} className="p-5" />
          <PanelSkeleton lines={2} className="p-5" />
        </SkeletonRegion>
      </div>
    )
  }

  const nothing = incoming.length === 0 && sent.length === 0

  return (
    <div className="mx-auto max-w-5xl px-5 py-14">
      <SectionTitle label="Your team" title="Invites" />

      {error && (
        <div className="mt-6">
          <Alert>{error}</Alert>
        </div>
      )}
      {nothing && !error && (
        <div className="mt-10">
          <EmptyState
            title="No invites"
            hint="Nothing is waiting on you and you have no pending invites out. Registration happens on the tournament page."
            action={
              <Button to="/tournaments" size="sm" variant="ghost">
                Find a tournament
              </Button>
            }
          />
        </div>
      )}

      {incoming.length > 0 && (
        <section className="mt-10">
          <SectionTitle
            label="Waiting on you"
            title="Incoming invites"
            action={<Chip tone="soon">{incoming.length} pending</Chip>}
          />
          <div className="mt-4 space-y-3">
            {incoming.map(({ invite, captain }) => (
              <Panel key={invite.id} className="p-5">
                <div className="flex flex-wrap items-center justify-between gap-4">
                  <div className="min-w-0">
                    <div className="flex flex-wrap items-center gap-3">
                      <p className="text-xl font-semibold uppercase leading-none tracking-[0.08em] text-val-white">
                        {invite.teamName}
                      </p>
                      <Chip tone="soon">Pending</Chip>
                    </div>
                    <p className="mt-2.5 text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                      {invite.tournamentName}
                    </p>
                    <p className="mt-2 text-[13px] text-val-muted">
                      {captain ? `Invited by ${captain}` : 'Invited by the team captain'}
                      {` - sent ${formatDate(invite.createdAt)} - expires ${formatDate(invite.expiresAt)}`}
                    </p>
                  </div>
                  <div className="flex gap-2">
                    <Button
                      size="sm"
                      disabled={busy}
                      onClick={() =>
                        run(() => acceptInvite(invite.id), `You joined ${invite.teamName}.`, invite.tournamentId)
                      }
                    >
                      Accept
                    </Button>
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy}
                      onClick={() => run(() => declineInvite(invite.id), 'Invite declined.', invite.tournamentId)}
                    >
                      Decline
                    </Button>
                  </div>
                </div>
              </Panel>
            ))}
          </div>
        </section>
      )}

      {sent.length > 0 && (
        <section className="mt-10">
          <SectionTitle label="Sent" title="Pending invites you sent" />
          <div className="mt-4 space-y-4">
            {sent.map(({ teamId, teamName, tournamentName, invites }) => (
              <Panel key={teamId} className="p-5">
                <div className="flex flex-wrap items-baseline justify-between gap-3 border-b border-line-soft pb-3">
                  <p className="text-lg font-semibold uppercase tracking-[0.08em] text-val-white">
                    {teamName}
                  </p>
                  <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">
                    {tournamentName}
                  </p>
                </div>
                <ul className="mt-3 space-y-2.5">
                  {invites.map((invite) => (
                    <li key={invite.id} className="flex flex-wrap items-center justify-between gap-3">
                      <span className="flex flex-wrap items-center gap-3 text-sm text-val-white/80">
                        {invite.invitedUserName ||
                          invite.invitedEmail ||
                          invite.invitedRiotId ||
                          'Invited player'}
                        {invite.invitedEmail && !invite.invitedUserName && (
                          <span className="text-xs uppercase tracking-[0.08em] text-val-muted">
                            not signed up yet
                          </span>
                        )}
                      </span>
                      <span className="flex items-center gap-4">
                        <span className="text-xs text-val-muted">
                          sent {formatDate(invite.createdAt)} - expires {formatDate(invite.expiresAt)}
                        </span>
                        <button
                          className="text-xs uppercase tracking-[0.08em] text-val-red hover:underline"
                          disabled={busy}
                          onClick={() => run(() => cancelInvite(invite.id), 'Invite cancelled.', invite.tournamentId)}
                        >
                          Cancel
                        </button>
                      </span>
                    </li>
                  ))}
                </ul>
              </Panel>
            ))}
          </div>
        </section>
      )}

      {!nothing && (
        <p className="mt-10 text-[13px] text-val-muted">
          Invite players from your{' '}
          <Link to="/team" className="text-val-red hover:underline">
            team page
          </Link>
          .
        </p>
      )}
    </div>
  )
}
