import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { Alert } from '../components/AuthShell'
import { INVITES_CHANGED } from '../components/Layout'
import { formatDate } from '../components/TournamentCard'
import { Button, Chip, EmptyState, Panel, PanelSkeleton, SectionTitle, SkeletonRegion } from '../components/ui'
import {
  acceptInvite,
  cancelInvite,
  declineInvite,
  getTeam,
  listMyInvites,
  listMyTeams,
  listTeamInvites,
} from '../api/teams'
import { useSession } from '../lib/session'
import { toast } from '../lib/toast'
import type { Invite, Team } from '../types'

type Incoming = {
  invite: Invite
  captain: string | null
}

type Sent = {
  team: Team
  invites: Invite[]
}

export default function InvitesPage() {
  const user = useSession()

  const [incoming, setIncoming] = useState<Incoming[]>([])
  const [sent, setSent] = useState<Sent[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const refresh = useCallback(async () => {
    try {
      const [mine, myInvites] = await Promise.all([listMyTeams(), listMyInvites()])
      const pending = myInvites.filter(
        (invite) => invite.status === 'Pending' && new Date(invite.expiresAt) > new Date(),
      )
      const captainOf = mine.filter((team) => team.captainUserId === user?.id)

      // The invite payload does not carry the sender, so read it off the team captain.
      const [invitingTeams, captainInvites] = await Promise.all([
        Promise.all(pending.map((invite) => getTeam(invite.teamId).catch(() => null))),
        Promise.all(captainOf.map((team) => listTeamInvites(team.id))),
      ])

      setIncoming(
        pending.map((invite, index) => ({
          invite,
          captain:
            invitingTeams[index]?.members.find((member) => member.role === 'Captain')?.userName ??
            null,
        })),
      )

      setSent(
        captainOf
          .map((team, index) => ({
            team,
            invites: captainInvites[index].filter(
              (invite) => invite.status === 'Pending' && new Date(invite.expiresAt) > new Date(),
            ),
          }))
          .filter((group) => group.invites.length > 0),
      )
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

  async function run(action: () => Promise<unknown>, done: string) {
    setError('')
    setBusy(true)
    try {
      await action()
      toast.success(done)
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
            hint="Nothing is waiting on you and you have no pending invites out. Your team page is where you start a team and invite players."
            action={
              <Button to="/team" size="sm" variant="ghost">
                Go to my team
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
                      <p className="font-display text-[20px] font-bold uppercase leading-none tracking-[0.02em] text-val-white">
                        {invite.teamName}
                      </p>
                      <Chip tone="soon">Pending</Chip>
                    </div>
                    <p className="mt-2.5 text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted">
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
                        run(() => acceptInvite(invite.id), `You joined ${invite.teamName}.`)
                      }
                    >
                      Accept
                    </Button>
                    <Button
                      size="sm"
                      variant="ghost"
                      disabled={busy}
                      onClick={() => run(() => declineInvite(invite.id), 'Invite declined.')}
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
            {sent.map(({ team, invites }) => (
              <Panel key={team.id} className="p-5">
                <div className="flex flex-wrap items-baseline justify-between gap-3 border-b border-line-soft pb-3">
                  <p className="font-display text-[18px] font-bold uppercase tracking-[0.02em] text-val-white">
                    {team.name}
                  </p>
                  <p className="text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted">
                    {team.tournamentName}
                  </p>
                </div>
                <ul className="mt-3 space-y-2.5">
                  {invites.map((invite) => (
                    <li key={invite.id} className="flex flex-wrap items-center justify-between gap-3">
                      <span className="flex flex-wrap items-center gap-3 text-[14px] text-val-white/80">
                        {invite.invitedUserName ||
                          invite.invitedEmail ||
                          invite.invitedRiotId ||
                          'Invited player'}
                        {invite.invitedEmail && !invite.invitedUserName && (
                          <span className="text-[12px] uppercase tracking-[0.2em] text-val-muted">
                            not signed up yet
                          </span>
                        )}
                      </span>
                      <span className="flex items-center gap-4">
                        <span className="text-[12px] text-val-muted">
                          sent {formatDate(invite.createdAt)} - expires {formatDate(invite.expiresAt)}
                        </span>
                        <button
                          className="text-[12px] uppercase tracking-[0.2em] text-val-red hover:underline"
                          disabled={busy}
                          onClick={() => run(() => cancelInvite(invite.id), 'Invite cancelled.')}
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
