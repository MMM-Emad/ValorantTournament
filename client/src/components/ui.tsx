import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'

type ButtonProps = {
  children: ReactNode
  to?: string
  // External link (the tournament Discord invite): a real anchor, new tab.
  href?: string
  onClick?: () => void
  variant?: 'primary' | 'ghost' | 'quiet'
  size?: 'sm' | 'md' | 'lg'
  type?: 'button' | 'submit'
  disabled?: boolean
  className?: string
}

const sizes = {
  sm: 'h-[38px] px-4 text-[13px]',
  md: 'h-[46px] px-6 text-[13px]',
  lg: 'h-[54px] px-8 text-[13px]',
}

const variants = {
  primary: 'bg-gradient-to-b from-val-red-bright via-val-red to-val-red-dark text-white shadow-[0_10px_28px_rgba(255,70,85,0.28)] hover:shadow-[0_12px_36px_rgba(255,70,85,0.42)] hover:brightness-110 active:brightness-95',
  ghost:
    'bg-white/[0.03] text-val-white shadow-[inset_0_0_0_1px_rgba(255,255,255,0.16)] backdrop-blur hover:bg-val-red/10 hover:text-val-white hover:shadow-[inset_0_0_0_1px_var(--color-val-red)]',
  quiet: 'text-val-red hover:text-val-white',
}

function Arrow() {
  return (
    <svg
      viewBox="0 0 16 16"
      className="h-3 w-3 shrink-0 transition-transform duration-200 group-hover:translate-x-1"
      aria-hidden
    >
      <path
        d="M1.5 8h12M9 3.5l4.5 4.5L9 12.5"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.6"
        strokeLinecap="square"
      />
    </svg>
  )
}

export function Button({
  children,
  to,
  href,
  onClick,
  variant = 'primary',
  size = 'md',
  type = 'button',
  disabled,
  className = '',
}: ButtonProps) {
  const cls = [
    'group inline-flex items-center justify-center gap-2.5 font-semibold uppercase tracking-[0.08em] transition-all duration-200 hover:-translate-y-px active:translate-y-0',
    sizes[size],
    variants[variant],
    variant === 'quiet' ? 'h-auto px-0' : 'cut-btn',
    disabled ? 'opacity-40 pointer-events-none' : '',
    className,
  ].join(' ')

  const body = (
    <>
      {children}
      {variant === 'quiet' && <Arrow />}
    </>
  )

  if (to) {
    return (
      <Link to={to} className={cls}>
        {body}
      </Link>
    )
  }

  if (href) {
    return (
      <a href={href} target="_blank" rel="noreferrer" className={cls}>
        {body}
      </a>
    )
  }

  return (
    <button type={type} onClick={onClick} disabled={disabled} className={cls}>
      {body}
    </button>
  )
}

export function Chip({
  children,
  tone = 'muted',
}: {
  children: ReactNode
  tone?: 'live' | 'soon' | 'done' | 'muted'
}) {
  const tones = {
    live: 'bg-gradient-to-b from-val-red-bright to-val-red-dark text-white shadow-[0_6px_18px_rgba(255,70,85,0.35)]',
    soon: 'bg-ink-deep/60 text-val-white shadow-[inset_0_0_0_1px_rgba(143,184,216,0.45)] backdrop-blur',
    done: 'bg-surface-2/90 text-val-muted shadow-[inset_0_0_0_1px_rgba(255,255,255,0.06)]',
    muted: 'bg-surface-2/90 text-val-muted shadow-[inset_0_0_0_1px_rgba(255,255,255,0.06)]',
  }
  return (
    <span
      className={`cut-tr inline-flex items-center gap-1.5 px-[10px] py-[5px] text-xs font-semibold uppercase tracking-[0.08em] ${tones[tone]}`}
    >
      {tone === 'live' && <span className="h-1.5 w-1.5 rounded-full bg-white animate-pulse" />}
      {children}
    </span>
  )
}

export function TrophyIcon({ className = 'h-4 w-4' }: { className?: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      className={`${className} shrink-0`}
      fill="none"
      stroke="currentColor"
      strokeWidth="1.7"
      strokeLinecap="square"
      aria-hidden
    >
      <path d="M7 3.5h10V9a5 5 0 0 1-10 0V3.5Z" />
      <path d="M7 5H4.2a2.8 2.8 0 0 0 2.9 4.6M17 5h2.8a2.8 2.8 0 0 1-2.9 4.6" />
      <path d="M12 14v3.2M8.5 20.5h7M9.8 17.2h4.4l.7 3.3H9.1l.7-3.3Z" />
    </svg>
  )
}

export function ShareIcon({ className = 'h-4 w-4' }: { className?: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      className={`${className} shrink-0`}
      fill="none"
      stroke="currentColor"
      strokeWidth="1.7"
      strokeLinecap="square"
      aria-hidden
    >
      <circle cx="6" cy="12" r="2.6" />
      <circle cx="17.5" cy="5.5" r="2.6" />
      <circle cx="17.5" cy="18.5" r="2.6" />
      <path d="m8.3 10.7 6.9-4M8.3 13.3l6.9 4" />
    </svg>
  )
}

// One set of words for a match status, the same ones the bracket uses.
export const matchStatusLabel = (status: string) =>
  status === 'Done' ? 'Finished' : status === 'AwaitingResult' ? 'Ready' : status

export function SectionTitle({
  label,
  title,
  action,
}: {
  label?: string
  title: string
  action?: ReactNode
}) {
  return (
    <div className="relative flex items-end justify-between gap-8 border-b border-line pb-[18px] after:absolute after:-bottom-px after:left-0 after:h-[2px] after:w-24 after:bg-gradient-to-r after:from-val-red after:to-transparent">
      <div className="flex flex-col gap-2.5">
        {label && <p className="label">{label}</p>}
        <h2 className="text-[28px] leading-none tracking-[-0.015em] md:text-[34px]">{title}</h2>
      </div>
      {action}
    </div>
  )
}

export function Stat({ value, label }: { value: string; label: string }) {
  return (
    <div className="relative border-l border-line pl-4 before:absolute before:-left-px before:top-0 before:h-7 before:w-[2px] before:bg-val-red">
      <div className="font-display text-[32px] font-bold leading-none tracking-[-0.02em] tabular md:text-[38px]">
        {value}
      </div>
      <div className="mt-2 text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">{label}</div>
    </div>
  )
}

export function Panel({
  children,
  className = '',
  flat = false,
}: {
  children: ReactNode
  className?: string
  // Flat drops the drop-shadow filter: hundreds of filtered cards (a
  // 300-team grid, a 1,022-match list) cost a compositor layer each.
  flat?: boolean
}) {
  return (
    <div className={`${flat ? 'panel-flat' : 'panel'} cut-tl-br border border-line ${className}`}>
      {children}
    </div>
  )
}

export function Field({
  label,
  ...props
}: { label: string } & React.InputHTMLAttributes<HTMLInputElement>) {
  return (
    <label className="block">
      <span className="text-xs font-semibold uppercase tracking-[0.08em] text-val-muted">{label}</span>
      <input
        {...props}
        className="mt-2 h-[48px] w-full border border-line bg-ink-deep/70 px-4 text-sm font-medium text-val-white shadow-[inset_0_1px_0_rgba(255,255,255,0.04)] outline-none transition-all duration-200 placeholder:text-val-muted/45 hover:border-val-muted/40 focus:border-val-red focus:bg-ink-2 focus:shadow-[inset_2px_0_0_0_var(--color-val-red),0_0_0_3px_rgba(255,70,85,0.14)]"
      />
    </label>
  )
}

export function EmptyState({
  title,
  hint,
  action,
}: {
  title: string
  hint?: string
  action?: ReactNode
}) {
  return (
    <div className="panel-flat relative flex flex-col items-center justify-center gap-2.5 overflow-hidden border border-dashed border-line px-6 py-16 text-center">
      <span className="cut-btn flex h-11 w-11 items-center justify-center border border-val-red/50 bg-val-red/10 font-display text-lg font-bold text-val-red">
        !
      </span>
      <p className="mt-1 font-display text-xl font-bold uppercase tracking-[0.02em] text-val-white">
        {title}
      </p>
      {hint && <p className="max-w-[420px] text-sm leading-relaxed text-val-muted">{hint}</p>}
      {action && <div className="mt-2">{action}</div>}
    </div>
  )
}

/* --- skeletons ------------------------------------------------------------ */

// One pulsing placeholder block. Compose these into the shape of the thing
// that is loading so the page does not jump when the data lands.
export function Skeleton({ className = '' }: { className?: string }) {
  return <div aria-hidden className={`skeleton ${className}`} />
}

// Wraps a page's loading shape: screen readers hear one "Loading" instead of
// walking a tree of empty blocks.
export function SkeletonRegion({
  label,
  className = '',
  children,
}: {
  label: string
  className?: string
  children: ReactNode
}) {
  return (
    <div role="status" aria-label={label} className={className}>
      {children}
    </div>
  )
}

// Same silhouette as TournamentCard: banner, title, meta line, footer rows.
export function TournamentCardSkeleton() {
  return (
    <div aria-hidden className="panel cut-tl-br flex flex-col border border-line">
      <Skeleton className="h-32 w-full" />
      <div className="flex flex-1 flex-col px-5 pb-5 pt-4">
        <Skeleton className="h-6 w-3/4" />
        <Skeleton className="mt-2.5 h-3 w-1/2" />
        <div className="mt-5 flex items-center justify-between border-t border-line-soft pt-4">
          <Skeleton className="h-3 w-16" />
          <Skeleton className="h-3 w-24" />
        </div>
        <div className="mt-auto pt-5">
          <div className="flex items-end justify-between">
            <Skeleton className="h-3 w-14" />
            <Skeleton className="h-4 w-8" />
          </div>
          <Skeleton className="mt-3 h-3 w-2/3" />
        </div>
      </div>
    </div>
  )
}

// A panel with a heading line and a few text lines: rosters, invite rows,
// feedback entries, profile sections.
export function PanelSkeleton({ lines = 3, className = '' }: { lines?: number; className?: string }) {
  return (
    <div aria-hidden className={`panel cut-tl-br border border-line p-6 ${className}`}>
      <Skeleton className="h-5 w-1/3" />
      <div className="mt-5 space-y-3">
        {Array.from({ length: lines }, (_, i) => (
          <Skeleton key={i} className={`h-3.5 ${i === lines - 1 ? 'w-1/2' : 'w-full'}`} />
        ))}
      </div>
    </div>
  )
}
