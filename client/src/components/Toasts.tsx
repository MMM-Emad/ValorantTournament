import { dismissToast, pauseToast, resumeToast, useToasts, type ToastItem } from '../lib/toast'

function ToastCard({ item }: { item: ToastItem }) {
  const isError = item.tone === 'error'
  return (
    <div
      role={isError ? 'alert' : 'status'}
      onMouseEnter={() => pauseToast(item.id)}
      onMouseLeave={() => resumeToast(item.id)}
      className="panel cut-tl-br pointer-events-auto flex w-full items-start gap-3 border border-line py-3 pl-4 pr-2 animate-toast-in sm:w-[360px]"
    >
      {/* Success stays in palette: an off-white bar and tick. Red is reserved
          for errors, the same red the inline alerts use. */}
      <span
        aria-hidden
        className={`mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center font-display text-[12px] font-bold ${
          isError ? 'bg-val-red text-white' : 'bg-val-white text-ink-deep'
        }`}
      >
        {isError ? '!' : '✓'}
      </span>
      <p className="min-w-0 flex-1 text-[13px] leading-relaxed text-val-white">{item.message}</p>
      <button
        type="button"
        aria-label="Dismiss notification"
        onClick={() => dismissToast(item.id)}
        className="shrink-0 px-2 py-0.5 font-display text-[14px] leading-none text-val-muted transition-colors hover:text-val-red"
      >
        ×
      </button>
    </div>
  )
}

export default function Toasts() {
  const toasts = useToasts()
  if (toasts.length === 0) return null
  return (
    <div className="pointer-events-none fixed inset-x-4 bottom-4 z-50 flex flex-col items-stretch gap-2 sm:inset-x-auto sm:right-5 sm:items-end">
      {toasts.map((item) => (
        <ToastCard key={item.id} item={item} />
      ))}
    </div>
  )
}
