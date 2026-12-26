import { useSyncExternalStore } from 'react'

export type ToastTone = 'success' | 'error'

export type ToastItem = {
  id: number
  tone: ToastTone
  message: string
}

// Toasts are an external store like the session: any page can fire one from an
// event handler without prop-drilling a context through the tree, and the one
// <Toasts/> in the layout renders whatever is current.
const MAX_TOASTS = 4
const DISMISS_MS = 4000

let current: ToastItem[] = []
let nextId = 1
const listeners = new Set<() => void>()
const timers = new Map<number, { handle: number; startedAt: number; remaining: number; paused: boolean }>()

function emit() {
  for (const listener of listeners) listener()
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

function schedule(id: number, ms: number) {
  const existing = timers.get(id)
  if (existing) window.clearTimeout(existing.handle)
  const handle = window.setTimeout(() => dismissToast(id), ms)
  timers.set(id, { handle, startedAt: Date.now(), remaining: ms, paused: false })
}

export function dismissToast(id: number) {
  const timer = timers.get(id)
  if (timer) {
    window.clearTimeout(timer.handle)
    timers.delete(id)
  }
  if (!current.some((t) => t.id === id)) return
  current = current.filter((t) => t.id !== id)
  emit()
}

// Hovering a toast holds it on screen; leaving resumes whatever time was left.
export function pauseToast(id: number) {
  const timer = timers.get(id)
  if (!timer || timer.paused) return
  // A tap on touch screens fires mouseenter with no matching mouseleave,
  // which would hold the toast on screen for good; only real hover pauses.
  if (!window.matchMedia('(hover: hover)').matches) return
  window.clearTimeout(timer.handle)
  timer.remaining = Math.max(0, timer.remaining - (Date.now() - timer.startedAt))
  timer.paused = true
}

export function resumeToast(id: number) {
  const timer = timers.get(id)
  if (!timer || !timer.paused) return
  schedule(id, timer.remaining)
}

function push(tone: ToastTone, message: string) {
  const item: ToastItem = { id: nextId++, tone, message }
  // Cap the stack: the oldest goes first so a burst of actions never walls
  // off the corner of the screen.
  const overflow = current.slice(0, Math.max(0, current.length - (MAX_TOASTS - 1)))
  for (const old of overflow) {
    const timer = timers.get(old.id)
    if (timer) {
      window.clearTimeout(timer.handle)
      timers.delete(old.id)
    }
  }
  current = [...current.slice(overflow.length), item]
  schedule(item.id, DISMISS_MS)
  emit()
}

export const toast = {
  success: (message: string) => push('success', message),
  error: (message: string) => push('error', message),
}

export function useToasts(): ToastItem[] {
  return useSyncExternalStore(subscribe, () => current, () => current)
}
