import { Component, type ErrorInfo, type ReactNode } from 'react'

type Props = { children: ReactNode }
type State = { failed: boolean }

// Last line of defence: a render crash anywhere under the routes (layout
// included) lands here instead of a blank white page. Standalone full-screen
// fallback on purpose — if the layout itself is what broke, the fallback must
// not depend on it. Reload is a full page load, not a state reset, because
// whatever state crashed the tree is probably still in memory.
export default class ErrorBoundary extends Component<Props, State> {
  state: State = { failed: false }

  static getDerivedStateFromError(): State {
    return { failed: true }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    // Console only for now; if a real error tracker (Sentry etc.) is added
    // later, this is the one place the report call goes. See OPS.md.
    console.error('[ErrorBoundary] render crash', error, info.componentStack)
  }

  render() {
    if (!this.state.failed) return this.props.children

    return (
      <div className="flex min-h-screen items-center justify-center px-4 py-16">
        <div className="panel cut-tr-bl w-full max-w-md border border-line px-8 py-10 text-center">
          <p className="label">Clutched</p>
          <h1 className="mt-3 text-4xl text-val-white">Something broke</h1>
          <div className="mx-auto mt-5 h-0.5 w-16 bg-val-red" aria-hidden="true" />
          <p className="mt-5 text-val-muted">
            The page hit an unexpected error. Reloading usually fixes it — if it
            keeps happening, tell an admin what you were doing when it broke.
          </p>
          <div className="mt-8 flex flex-col gap-3 sm:flex-row sm:justify-center">
            <button
              type="button"
              onClick={() => window.location.reload()}
              className="cut-btn bg-val-red px-6 py-3 font-display text-sm font-bold uppercase tracking-[0.14em] text-white transition-colors hover:bg-val-red-dark"
            >
              Reload
            </button>
            <a
              href="/"
              className="cut-btn border border-line px-6 py-3 font-display text-sm font-bold uppercase tracking-[0.14em] text-val-white transition-colors hover:border-val-red/60 hover:text-val-red-bright"
            >
              Go home
            </a>
          </div>
        </div>
      </div>
    )
  }
}
