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
