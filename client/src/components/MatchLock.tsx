import { useEffect } from 'react'
import { Panel } from './ui'
import { Countdown } from './Countdown'

// Shown instead of the match room until the round time arrives. Reloads itself the moment
// the match opens, so nobody has to sit on refresh.
export default function MatchLock({ scheduledAt }: { scheduledAt: string | null }) {
  useEffect(() => {
    // No time set yet, a time that moved, or a client clock ahead of the
    // server: poll so the room opens when it should instead of never.
    const opensAt = scheduledAt ? new Date(scheduledAt).getTime() : Number.NaN
    if (Number.isNaN(opensAt) || opensAt <= Date.now()) {
      // A small clock skew (client ahead of the server) lands here with
      // the match about to open; 10s keeps the wait short without
      // hammering reloads for a round with no time set yet.
      const poll = window.setInterval(() => window.location.reload(), 10_000)
      return () => window.clearInterval(poll)
    }

    const opensIn = opensAt - Date.now()

    // setTimeout overflows past about 24.8 days and fires immediately, which
    // would reload-loop a match scheduled further out. Cap the wait at a day;
    // the reload re-arms it, and the match still opens on time.
    const wait = Math.min(opensIn + 1000, 24 * 60 * 60 * 1000)
    const timer = window.setTimeout(() => window.location.reload(), wait)
    return () => window.clearTimeout(timer)
  }, [scheduledAt])

  return (
    <Panel className="mt-8 p-8 text-center">
      <p className="text-xs uppercase tracking-[0.3em] text-val-muted">Closed</p>
      <h2 className="mt-3 font-display text-3xl uppercase">This match has not opened yet</h2>
      <p className="mx-auto mt-4 max-w-md text-sm text-val-muted">
        {scheduledAt
          ? `It opens on ${new Date(scheduledAt).toLocaleString('en-GB', {
              day: '2-digit',
              month: 'short',
              hour: '2-digit',
              minute: '2-digit',
            })}.`
          : 'The admin has not set a time for this round yet.'}
      </p>
      {scheduledAt && (
        <Countdown
          target={scheduledAt}
          label="Opens in"
          className="mt-4 block font-display text-2xl uppercase tracking-[0.08em] text-val-red"
        />
      )}
    </Panel>
  )
}
