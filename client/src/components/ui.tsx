import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'

type ButtonProps = {
  children: ReactNode
  to?: string
  onClick?: () => void
  variant?: 'primary' | 'ghost' | 'quiet'
  size?: 'sm' | 'md' | 'lg'
  type?: 'button' | 'submit'
  disabled?: boolean
  className?: string
}

const sizes = {
  sm: 'px-4 py-2 text-xs',
  md: 'px-6 py-3 text-sm',
  lg: 'px-8 py-4 text-base',
}

const variants = {
  primary:
    'bg-val-red text-ink-deep hover:bg-val-white hover:text-ink-deep shadow-[0_10px_30px_-12px_rgba(255,70,85,0.9)]',
  ghost:
    'border border-line text-val-white hover:border-val-red hover:text-val-red bg-transparent',
  quiet: 'text-val-muted hover:text-val-white bg-transparent',
}

export function Button({
  children,
  to,
  onClick,
  variant = 'primary',
  size = 'md',
  type = 'button',
  disabled,
  className = '',
}: ButtonProps) {
  const cls = [
    'cut-tr inline-flex items-center justify-center gap-2 font-display uppercase tracking-[0.16em] transition-all duration-200',
    sizes[size],
    variants[variant],
    disabled ? 'opacity-40 pointer-events-none' : '',
    className,
  ].join(' ')

  if (to) {
    return (
      <Link to={to} className={cls}>
        {children}
      </Link>
    )
  }

  return (
    <button type={type} onClick={onClick} disabled={disabled} className={cls}>
      {children}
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
    live: 'bg-val-red text-ink-deep',
    soon: 'bg-val-white text-ink-deep',
    done: 'bg-surface-2 text-val-muted',
    muted: 'bg-surface-2 text-val-muted',
  }
  return (
    <span
      className={`inline-flex items-center gap-1.5 px-2.5 py-1 font-display text-[10px] uppercase tracking-[0.2em] ${tones[tone]}`}
    >
      {tone === 'live' && <span className="h-1.5 w-1.5 rounded-full bg-ink-deep animate-pulse" />}
      {children}
    </span>
  )
}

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
    <div className="flex items-end justify-between gap-6 border-b border-line-soft pb-4">
      <div>
        {label && <p className="label mb-2">{label}</p>}
        <h2 className="text-3xl md:text-4xl">{title}</h2>
      </div>
      {action}
    </div>
  )
}

export function Stat({ value, label }: { value: string; label: string }) {
  return (
    <div className="border-l border-line pl-4">
      <div className="font-display text-3xl tabular md:text-4xl">{value}</div>
      <div className="mt-1 text-[11px] uppercase tracking-[0.22em] text-val-muted">{label}</div>
    </div>
  )
}

export function Panel({ children, className = '' }: { children: ReactNode; className?: string }) {
  return (
    <div className={`cut-tl-br border border-line bg-surface/60 backdrop-blur-sm ${className}`}>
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
      <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">{label}</span>
      <input
        {...props}
        className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none transition-all duration-200 placeholder:text-val-muted/60 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
      />
    </label>
  )
}

export function EmptyState({ title, hint }: { title: string; hint?: string }) {
  return (
    <div className="cut-tl-br border border-dashed border-line bg-surface/30 px-6 py-14 text-center">
      <p className="font-display text-xl uppercase tracking-wide text-val-white">{title}</p>
      {hint && <p className="mt-2 text-sm text-val-muted">{hint}</p>}
    </div>
  )
}
