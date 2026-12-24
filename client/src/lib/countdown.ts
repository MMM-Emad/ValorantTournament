import { useSyncExternalStore } from 'react'

// One shared 1s tick for every countdown on the page, in the same
// external-store shape as the toast/session stores: a grid of tournament
// cards runs a single interval between them, and only the small countdown
// leaf components re-render each second, never the cards around them.
let now = Date.now()
let timer: number | null = null
const listeners = new Set<() => void>()

function subscribe(listener: () => void) {
  listeners.add(listener)
  if (timer === null) {
    // Fresh snapshot for the first subscriber: the module-level `now` may be
    // from whenever the bundle loaded. React re-reads the snapshot right
    // after subscribing, so this lands before the first tick.
    now = Date.now()
    timer = window.setInterval(() => {
      now = Date.now()
      for (const l of listeners) l()
    }, 1000)
  }
  return () => {
    listeners.delete(listener)
    if (listeners.size === 0 && timer !== null) {
      window.clearInterval(timer)
      timer = null
    }
  }
}

export function useNow(): number {
  return useSyncExternalStore(subscribe, () => now, () => now)
}

// Compact remaining time: "2d 4h", "3h 12m", "12m 30s", "45s". The second
// unit drops when it is zero ("2d", "3h", "12m").
export function formatCountdown(ms: number): string {
  const totalSeconds = Math.max(1, Math.ceil(ms / 1000))
  const days = Math.floor(totalSeconds / 86400)
  const hours = Math.floor((totalSeconds % 86400) / 3600)
  const minutes = Math.floor((totalSeconds % 3600) / 60)
  const seconds = totalSeconds % 60

  if (days > 0) return hours > 0 ? `${days}d ${hours}h` : `${days}d`
  if (hours > 0) return minutes > 0 ? `${hours}h ${minutes}m` : `${hours}h`
  if (minutes > 0) return seconds > 0 ? `${minutes}m ${seconds}s` : `${minutes}m`
  return `${seconds}s`
}
