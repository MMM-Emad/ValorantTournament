import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import App from './App'
import './index.css'
import { onIdentityChange } from './lib/session'

// Errors outside React's render path (event handlers, timers, stray promise
// rejections) never reach the ErrorBoundary. Log them with a stable prefix so
// they are findable in a player's console screenshot; no reporting endpoint
// yet — if one is added, these two listeners plus ErrorBoundary are the
// places to wire it. See OPS.md.
window.addEventListener('error', (event) => {
  console.error('[window.error]', event.error ?? event.message, event.filename, event.lineno)
})

window.addEventListener('unhandledrejection', (event) => {
  console.error('[unhandledrejection]', event.reason)
})

// A 4xx is the server's final answer (not found, refused, rate-limited):
// retrying it only repeats the refusal. Network trouble and 5xx keep the
// one retry. Errors arrive as ApiError (status) or raw AxiosError
// (response.status) depending on the api module, so read both shapes.
function queryRetry(failureCount: number, error: unknown): boolean {
  const status =
    (error as { status?: unknown; response?: { status?: unknown } } | null)?.status ??
    (error as { response?: { status?: unknown } } | null)?.response?.status
  if (typeof status === 'number' && status >= 400 && status < 500) return false
  return failureCount < 1
}

const queryClient = new QueryClient({
  defaultOptions: {
    // 30s fresh: hopping between pages reuses the cache instead of
    // refetching every mount; mutations still invalidate explicitly.
    queries: { retry: queryRetry, staleTime: 30_000, refetchOnWindowFocus: false },
  },
})

// Cached queries belong to whoever was signed in when they ran; a different
// account (this tab or another) starts from an empty cache.
onIdentityChange(() => queryClient.clear())

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <App />
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
)