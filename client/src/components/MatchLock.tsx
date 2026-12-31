import { useEffect, useRef } from 'react'
import { Button, Panel } from './ui'
import { Countdown } from './Countdown'
import { useNow } from '../lib/countdown'

// Appears once the scheduled time has passed but the room still reads
// locked (the check is in flight, or the client clock is ahead of the
// server): a way to ask again now instead of waiting out the poll. A
// leaf on the shared 1s tick, like Countdown, so the panel around it
// does not re-render every second.
function CheckNow({ scheduledAt, onCheckUnlock }: { scheduledAt: string; onCheckUnlock: () => void }) {
  const now = useNow()
  const opensAt = new Date(scheduledAt).getTime()
  if (Number.isNaN(opensAt) || now < opensAt) return null
  return (
    <Button size="sm" variant="ghost" className="mt-4" onClick={onCheckUnlock}>
      Check now
    </Button>
  )
}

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
    // The first return to the tab after the time has passed earns one
    // short jittered check instead of the long poll: coming back to a
    // match that should already be open and waiting 30-45s for it (with
    // no countdown left to watch) read as the room being stuck. Only
    // the first return — if that check still reads locked, the client
    // clock is likely ahead of the server and the long poll (plus the
    // Check now button) is the right pace, not a 2s loop.
    let dueReturnCheckUsed = false
    let dueReturnCheckPending = false
    let timerPending = false
    let away = false

    const schedule = (returned = false) => {
      const opensAt = scheduledAt ? new Date(scheduledAt).getTime() : Number.NaN
      const opensIn = opensAt - Date.now()
      const dueReturn = returned && !dueReturnCheckUsed && !Number.isNaN(opensAt) && opensIn <= 0
      // A return with a check already armed keeps that check, unless it
      // earns the short due check above: focus and visibilitychange both
      // fire on one return, and re-arming on each would replace the
      // short check with the long poll — or, on repeated returns, keep
      // pushing the long poll 30-45s out so it never fires at all.
      if (returned && timerPending && !dueReturn) return
      window.clearTimeout(timer)
      timerPending = false
      dueReturnCheckPending = false
      if (stopped || document.hidden) return
      // Known future time: check 1-6s after it (jittered, so a round
      // opening is not a thundering herd). No time yet, or the client
      // clock is ahead of the server and the match reads locked past
      // its time: poll every 30-45s. setTimeout overflows past about
      // 24.8 days and fires immediately, so cap the wait at a day; the
      // check re-arms it via the parent refetch.
      const wait = dueReturn
        ? 500 + Math.random() * 2000
        : Number.isNaN(opensAt) || opensIn <= 0
          ? 30_000 + Math.random() * 15_000
          : Math.min(opensIn + 1000 + Math.random() * 5000, 24 * 60 * 60 * 1000)
      if (dueReturn) {
        dueReturnCheckUsed = true
        dueReturnCheckPending = true
      }
      timerPending = true
      timer = window.setTimeout(() => {
        timerPending = false
        dueReturnCheckPending = false
        checkRef.current()
        schedule()
      }, wait)
    }

    const onVisibility = () => {
      if (document.hidden) {
        away = true
        window.clearTimeout(timer)
        timerPending = false
        // The short check never fired, so it does not count as used:
        // the next return still earns it.
        if (dueReturnCheckPending) dueReturnCheckUsed = false
        dueReturnCheckPending = false
      } else {
        away = false
        schedule(true)
      }
    }
    // Returning from another app can leave the tab visible the whole
    // time (second monitor, occluded window), so focus counts as a
    // return too — but only after a blur, or every click into the page
    // would re-arm the timer.
    const onBlur = () => {
      away = true
    }
    const onFocus = () => {
      if (!away) return
      away = false
      schedule(true)
    }
    document.addEventListener('visibilitychange', onVisibility)
    window.addEventListener('blur', onBlur)
    window.addEventListener('focus', onFocus)
    schedule()
    return () => {
      stopped = true
      window.clearTimeout(timer)
      document.removeEventListener('visibilitychange', onVisibility)
      window.removeEventListener('blur', onBlur)
      window.removeEventListener('focus', onFocus)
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
        <>
          <Countdown
            target={scheduledAt}
            label="Opens in"
            pastLabel="Opening now..."
            className="mt-4 block font-display text-2xl uppercase tracking-[0.08em] text-val-red"
          />
          <CheckNow scheduledAt={scheduledAt} onCheckUnlock={onCheckUnlock} />
        </>
      )}
    </Panel>
  )
}
