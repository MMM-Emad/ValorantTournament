import type { ReactNode } from 'react'

type AuthShellProps = {
  eyebrow: string
  title: ReactNode
  description?: string
  bullets?: string[]
  children: ReactNode
}

export default function AuthShell({ eyebrow, title, description, bullets, children }: AuthShellProps) {
  return (
    <div className="mx-auto grid max-w-5xl gap-0 px-5 py-16 lg:grid-cols-2 lg:py-20">
      <div className="panel relative hidden flex-col overflow-hidden border border-line p-10 lg:flex cut-tl-br">
        <div
          className="pointer-events-none absolute inset-0 opacity-80"
          style={{
            background:
              'radial-gradient(80% 60% at 0% 100%, rgba(255,70,85,0.18), transparent 65%), linear-gradient(160deg, rgba(28,28,28,0.6), transparent 60%)',
          }}
          aria-hidden
        />
        <div className="absolute inset-0 grid-lines opacity-40" aria-hidden />

        <div className="relative">
          <p className="label">{eyebrow}</p>
          <h1 className="mt-5 text-5xl leading-[0.98]">{title}</h1>
          {description ? (
            <p className="mt-6 max-w-sm text-sm leading-relaxed text-val-muted">{description}</p>
          ) : null}
        </div>

        {bullets && bullets.length > 0 ? (
          <div className="relative mt-auto space-y-3 pt-12 text-xs uppercase text-val-muted">
            {bullets.map((line) => (
              <div key={line} className="flex items-center gap-3">
                <span className="h-px w-8 shrink-0 bg-val-red" />
                {line}
              </div>
            ))}
          </div>
        ) : null}
      </div>

      <div className="panel-flat border border-line-soft p-8 shadow-[0_24px_48px_rgba(0,0,0,0.4)] sm:p-10">{children}</div>
    </div>
  )
}

export function Alert({ tone = 'error', children }: { tone?: 'error' | 'success' | 'info'; children: ReactNode }) {
  const tones = {
    error: 'border-val-red bg-val-red/10 text-val-red',
    success: 'border-emerald-500/70 bg-emerald-500/10 text-emerald-300',
    info: 'border-line bg-surface/60 text-val-muted',
  }
  return (
    <p className={`border-l-2 px-3 py-2 text-sm ${tones[tone]}`} role={tone === 'error' ? 'alert' : undefined}>
      {children}
    </p>
  )
}

export function FieldHint({ children }: { children: ReactNode }) {
  return <p className="mt-1.5 text-[12px] leading-relaxed text-val-muted">{children}</p>
}

export function PasswordRules({ value }: { value: string }) {
  const rules = [
    { label: 'At least 8 characters', ok: value.length >= 8 },
    { label: 'Upper and lower case', ok: /[a-z]/.test(value) && /[A-Z]/.test(value) },
    { label: 'A number', ok: /\d/.test(value) },
    { label: 'A symbol', ok: /[^A-Za-z0-9]/.test(value) },
  ]
  if (!value) return null
  return (
    <ul className="mt-2 grid grid-cols-2 gap-1 text-[12px] text-val-muted">
      {rules.map((rule) => (
        <li key={rule.label} className={rule.ok ? 'text-emerald-300' : ''}>
          {rule.ok ? 'ok' : '--'} {rule.label}
        </li>
      ))}
    </ul>
  )
}