import { useState } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { logout } from '../api/auth'
import { session } from '../lib/session'
import { Button } from './ui'

const publicLinks = [
  { to: '/', label: 'Home', end: true },
  { to: '/tournaments', label: 'Tournaments', end: false },
]

const playerLinks = [{ to: '/team', label: 'My team', end: false }]

const adminLinks = [
  { to: '/admin/tournaments', label: 'Manage', end: false },
  { to: '/admin/maps', label: 'Maps', end: false },
  { to: '/admin/admins', label: 'Admins', end: false },
]

function NavItem({ to, label, end }: { to: string; label: string; end: boolean }) {
  return (
    <NavLink
      to={to}
      end={end}
      className={({ isActive }) =>
        [
          'relative py-2 font-display text-sm uppercase tracking-[0.2em] transition-colors',
          isActive ? 'text-val-white' : 'text-val-muted hover:text-val-white',
          'after:absolute after:-bottom-0.5 after:left-0 after:h-0.5 after:bg-val-red after:transition-all after:duration-300',
          isActive ? 'after:w-full' : 'after:w-0 hover:after:w-full',
        ].join(' ')
      }
    >
      {label}
    </NavLink>
  )
}

export default function Layout() {
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const [open, setOpen] = useState(false)
  const isLogin = pathname === '/login'
  const user = session.get()
  const signedIn = Boolean(user)
  const links = !signedIn
    ? publicLinks
    : user?.role === 'Admin'
      ? [...publicLinks, ...playerLinks, ...adminLinks]
      : [...publicLinks, ...playerLinks]

  return (
    <div className="flex min-h-screen flex-col">
      <header className="sticky top-0 z-30 border-b border-line-soft bg-ink-deep/85 backdrop-blur-md">
        <div className="mx-auto flex h-16 max-w-6xl items-center gap-8 px-5">
          <Link to="/" className="flex items-baseline gap-2" onClick={() => setOpen(false)}>
            <span className="font-display text-2xl leading-none tracking-[0.08em]">VALORANT</span>
            <span className="font-display text-2xl leading-none tracking-[0.08em] text-val-red">5V5</span>
          </Link>

          <nav className="hidden items-center gap-7 md:flex">
            {links.map((l) => (
              <NavItem key={l.to} {...l} />
            ))}
          </nav>

          <div className="ml-auto flex items-center gap-3">
            {signedIn ? (
              <div className="flex items-center gap-4">
                <span className="hidden text-xs uppercase tracking-[0.18em] text-val-muted sm:inline">
                  {user?.userName}
                </span>
                <button
                  onClick={async () => {
                    await logout()
                    navigate('/login')
                  }}
                  className="font-display text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
                >
                  Sign out
                </button>
              </div>
            ) : !isLogin ? (
              <div className="hidden md:block">
                <Button to="/login" size="sm" variant="ghost">
                  Sign in
                </Button>
              </div>
            ) : null}

            <button
              onClick={() => setOpen((v) => !v)}
              aria-label="Menu"
              className="flex h-9 w-9 flex-col items-center justify-center gap-1.5 border border-line md:hidden"
            >
              <span className="h-px w-4 bg-val-white" />
              <span className="h-px w-4 bg-val-white" />
              <span className="h-px w-4 bg-val-white" />
            </button>
          </div>
        </div>

        {open && (
          <nav className="border-t border-line-soft bg-ink-deep px-5 py-4 md:hidden">
            <div className="flex flex-col gap-4">
              {links.map((l) => (
                <NavItem key={l.to} {...l} />
              ))}
              {!signedIn && (
                <Button to="/login" size="sm" variant="ghost">
                  Sign in
                </Button>
              )}
            </div>
          </nav>
        )}
      </header>

      <main className="flex-1">
        <Outlet />
      </main>

      <footer className="border-t border-line-soft bg-ink-deep">
        <div className="mx-auto max-w-6xl px-5">
          <div className="flex flex-col gap-6 py-10 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <div className="flex items-baseline gap-2">
                <span className="font-display text-lg tracking-[0.08em]">VALORANT</span>
                <span className="font-display text-lg tracking-[0.08em] text-val-red">5V5</span>
              </div>
              <p className="mt-2 text-xs uppercase tracking-[0.2em] text-val-muted">
                Community tournaments - built by players
              </p>
            </div>

            <p className="text-xs uppercase tracking-[0.2em] text-val-muted">
              Developed by{' '}
              <span className="font-display tracking-[0.18em] text-val-white">SHERLOCK</span>
            </p>
          </div>

          <div className="border-t border-line-soft py-5 text-[11px] uppercase tracking-[0.18em] text-val-muted/70">
            <p>&copy; 2026 Valorant 5v5. All rights reserved.</p>
          </div>
        </div>
      </footer>
    </div>
  )
}