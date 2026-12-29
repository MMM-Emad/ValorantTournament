import { useEffect, useRef } from 'react'
import { Panel } from './ui'
import { Countdown } from './Countdown'

// Shown instead of the match room until the round time arrives. It asks
// the parent to silently refetch the match when the room should open —
// never a full page reload: a round opening used to reload every waiting
// browser in the same second (wiping the in-memory token and firing a
// page-load of API requests each), and a round with no time set reloaded
// every 10 seconds forever. Jitter spreads the checks out, and a hidden
// tab does not check at all until it is looked at again.
export default function MatchLock({
  scheduledAt,
  onCheckUnlock,
}: {
  scheduledAt: string | null
  onCheckUnlock: () => void
}) {
  const checkRef = useRef(onCheckUnlock)
  useEffect(() => {
    checkRef.current = onCheckUnlock
  }, [onCheckUnlock])

  useEffect(() => {
    let timer: number | undefined
    let stopped = false

    const schedule = () => {
      window.clearTimeout(timer)
      if (stopped || document.hidden) return
      const opensAt = scheduledAt ? new Date(scheduledAt).getTime() : Number.NaN
      const opensIn = opensAt - Date.now()
      // Known future time: check 1-6s after it (jittered, so a round
      // opening is not a thundering herd). No time yet, or the client
      // clock is ahead of the server and the match reads locked past
      // its time: poll every 30-45s. setTimeout overflows past about
      // 24.8 days and fires immediately, so cap the wait at a day; the
      // check re-arms it via the parent refetch.
      const wait =
        Number.isNaN(opensAt) || opensIn <= 0
          ? 30_000 + Math.random() * 15_000
          : Math.min(opensIn + 1000 + Math.random() * 5000, 24 * 60 * 60 * 1000)
      timer = window.setTimeout(() => {
        checkRef.current()
        schedule()
      }, wait)
    }

    const onVisibility = () => {
      if (document.hidden) window.clearTimeout(timer)
      else schedule()
    }
    document.addEventListener('visibilitychange', onVisibility)
    schedule()
    return () => {
      stopped = true
      window.clearTimeout(timer)
      document.removeEventListener('visibilitychange', onVisibility)
    }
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
