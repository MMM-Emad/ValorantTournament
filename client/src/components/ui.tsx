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
  sm: 'h-[38px] px-4 text-[12px]',
  md: 'h-[46px] px-6 text-[12px]',
  lg: 'h-[54px] px-8 text-[13px]',
}

const variants = {
  primary: 'bg-val-red text-white hover:bg-val-red-dark',
  ghost:
    'text-val-white shadow-[inset_0_0_0_1px_rgba(255,255,255,0.12)] hover:text-val-red hover:shadow-[inset_0_0_0_1px_var(--color-val-red)]',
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
  onClick,
  variant = 'primary',
  size = 'md',
  type = 'button',
  disabled,
  className = '',
}: ButtonProps) {
  const cls = [
    'group inline-flex items-center justify-center gap-2.5 font-display font-bold uppercase tracking-[0.12em] transition-colors duration-200',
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
    live: 'bg-val-red text-white',
    soon: 'text-val-muted shadow-[inset_0_0_0_1px_rgba(255,255,255,0.12)]',
    done: 'bg-surface-2 text-val-muted',
    muted: 'bg-surface-2 text-val-muted',
  }
  return (
    <span
      className={`inline-flex items-center gap-1.5 px-[9px] py-[5px] font-display text-[12px] font-bold uppercase tracking-[0.14em] ${tones[tone]}`}
    >
      {tone === 'live' && <span className="h-1.5 w-1.5 rounded-full bg-white animate-pulse" />}
      {children}
    </span>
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
    <div className="flex items-end justify-between gap-8 border-b border-line pb-[18px]">
      <div className="flex flex-col gap-2.5">
        {label && <p className="label">{label}</p>}
        <h2 className="text-[26px] leading-none tracking-[-0.015em] md:text-[30px]">{title}</h2>
      </div>
      {action}
    </div>
  )
}

export function Stat({ value, label }: { value: string; label: string }) {
  return (
    <div className="border-l border-line pl-4">
      <div className="font-display text-[32px] font-bold leading-none tracking-[-0.02em] tabular md:text-[38px]">
        {value}
      </div>
      <div className="mt-2 text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">{label}</div>
    </div>
  )
}

export function Panel({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <div className={`cut-tl-br border border-line bg-surface ${className}`}>{children}</div>
}

export function Field({
  label,
  ...props
}: { label: string } & React.InputHTMLAttributes<HTMLInputElement>) {
  return (
    <label className="block">
      <span className="text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted">{label}</span>
      <input
        {...props}
        className="mt-2 h-[46px] w-full border border-line bg-ink-2 px-4 text-[14px] font-medium text-val-white outline-none transition-colors duration-200 placeholder:text-val-muted/50 focus:border-val-red focus:shadow-[inset_2px_0_0_0_var(--color-val-red)]"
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
    <div className="flex flex-col items-center justify-center gap-2.5 border border-dashed border-line px-6 py-16 text-center">
      <span className="flex h-11 w-11 items-center justify-center rounded-full border-2 border-val-muted/60 font-display text-lg font-bold text-val-muted">
        !
      </span>
      <p className="mt-1 font-display text-[20px] font-bold uppercase tracking-[0.02em] text-val-white">
        {title}
      </p>
      {hint && <p className="max-w-[420px] text-[14px] leading-relaxed text-val-muted">{hint}</p>}
      {action && <div className="mt-2">{action}</div>}
    </div>
  )
}
