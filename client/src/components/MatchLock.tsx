import { useEffect } from 'react'
import { Panel } from './ui'
import { Countdown } from './Countdown'

// Shown instead of the match room until the round time arrives. Reloads itself the moment
// the match opens, so nobody has to sit on refresh.
export default function MatchLock({ scheduledAt }: { scheduledAt: string | null }) {
  useEffect(() => {
    if (!scheduledAt) return

    const opensIn = new Date(scheduledAt).getTime() - Date.now()
    if (opensIn <= 0) return

    // setTimeout overflows past about 24.8 days and fires immediately, which
    // would reload-loop a match scheduled further out. Cap the wait at a day;
    // the reload re-arms it, and the match still opens on time.
    const wait = Math.min(opensIn + 1000, 24 * 60 * 60 * 1000)
    const timer = window.setTimeout(() => window.location.reload(), wait)
    return () => window.clearTimeout(timer)
  }, [scheduledAt])

  return (
    <Panel className="mt-8 p-8 text-center">
      <p className="text-[12px] uppercase tracking-[0.3em] text-val-muted">Closed</p>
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
