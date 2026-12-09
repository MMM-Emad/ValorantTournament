import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom'
import { logout } from '../api/auth'
import { tokenStore } from '../lib/api'

const navLink = ({ isActive }: { isActive: boolean }) =>
  [
    'font-display uppercase tracking-widest text-sm px-3 py-2 transition-colors',
    isActive ? 'text-val-red' : 'text-val-muted hover:text-val-white',
  ].join(' ')

export default function Layout() {
  const navigate = useNavigate()
  const signedIn = Boolean(tokenStore.get())

  return (
    <div className="min-h-screen flex flex-col">
      <header className="border-b border-line bg-ink-deep/80 backdrop-blur sticky top-0 z-20">
        <div className="mx-auto max-w-6xl px-4 h-16 flex items-center gap-6">
          <Link to="/" className="flex items-baseline gap-2">
            <span className="font-display text-2xl tracking-wider">VALORANT</span>
            <span className="font-display text-2xl tracking-wider text-val-red">5V5</span>
          </Link>

          <nav className="flex items-center gap-1 ml-4">
            <NavLink to="/" className={navLink} end>
              Home
            </NavLink>
            <NavLink to="/admin/maps" className={navLink}>
              Maps
            </NavLink>
          </nav>

          <div className="ml-auto flex items-center gap-3">
            {signedIn ? (
              <button
                onClick={() => {
                  logout()
                  navigate('/login')
                }}
                className="font-display uppercase tracking-widest text-sm text-val-muted hover:text-val-red transition-colors"
              >
                Sign out
              </button>
            ) : (
              <Link
                to="/login"
                className="chamfer-sm bg-val-red px-4 py-2 font-display uppercase tracking-widest text-sm text-ink-deep hover:bg-val-red/90 transition-colors"
              >
                Sign in
              </Link>
            )}
          </div>
        </div>
      </header>

      <main className="mx-auto w-full max-w-6xl px-4 py-10 flex-1">
        <Outlet />
      </main>

      <footer className="border-t border-line py-6">
        <div className="mx-auto max-w-6xl px-4 text-xs text-val-muted uppercase tracking-widest">
          Valorant 5v5 â€” community tournaments
        </div>
      </footer>
    </div>
  )
}
