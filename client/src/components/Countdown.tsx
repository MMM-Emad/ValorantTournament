import { formatCountdown, useNow } from '../lib/countdown'

type CountdownProps = {
  target: string | null | undefined
  // Prefix while the target is still ahead, e.g. "Closes in".
  label: string
  // Shown once the target has passed ("Live now", "Started"). Without one
  // the countdown simply disappears at zero.
  pastLabel?: string
  className?: string
}

// A leaf on the shared 1s tick (lib/countdown): this span re-renders each
// second, the card or page around it does not.
// "Registration not open" vs "Registration closed". Reading the clock in the page
// body made the whole detail page re-render every second (and the React compiler
// skip it); as a leaf on the shared tick, only this label updates.
export function RegistrationState({ openAt }: { openAt: string }) {
  const now = useNow()
  const opens = new Date(openAt).getTime()
  if (Number.isNaN(opens)) return null
  return <>{opens > now ? 'Registration not open' : 'Registration closed'}</>
}

export function Countdown({ target, label, pastLabel, className = '' }: CountdownProps) {
  const now = useNow()
  if (!target) return null

  const remaining = new Date(target).getTime() - now
  if (Number.isNaN(remaining)) return null
  if (remaining <= 0) {
    return pastLabel ? <span className={className}>{pastLabel}</span> : null
  }
  return (
    <span className={`tabular ${className}`}>
      {label} {formatCountdown(remaining)}
    </span>
  )
}
