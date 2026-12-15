import { useEffect, useState } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { logout } from '../api/auth'
import { listMyInvites } from '../api/teams'
import { session } from '../lib/session'
import { Button } from './ui'
import { CONTACT_EMAIL } from '../pages/ContactPage'

// Fired by the invites page after accepting, declining or cancelling, so the
// nav badge refreshes without polling.
export const INVITES_CHANGED = 'vt:invites-changed'

const publicLinks = [
  { to: '/', label: 'Home', end: true },
  { to: '/tournaments', label: 'Tournaments', end: false },
]

const playerLinks = [
  { to: '/team', label: 'My team', end: false },
  { to: '/invites', label: 'Invites', end: false },
]

const adminLinks = [
  { to: '/admin/tournaments', label: 'Manage', end: false },
  { to: '/admin/maps', label: 'Maps', end: false },
  { to: '/admin/admins', label: 'Admins', end: false },
  { to: '/admin/feedback', label: 'Feedback', end: false },
]

const wordmark =
  'font-display font-bold uppercase leading-none tracking-[0.06em] [text-shadow:3px_3px_0_var(--color-val-red)]'

function NavItem({
  to,
  label,
  end,
  badge,
}: {
  to: string
  label: string
  end: boolean
  badge?: number
}) {
  return (
    <NavLink
      to={to}
      end={end}
      className={({ isActive }) =>
        [
          'relative py-1.5 font-display text-[12px] font-bold uppercase tracking-[0.14em] transition-colors',
          isActive ? 'text-val-white' : 'text-val-muted hover:text-val-white',
          'after:absolute after:-bottom-0.5 after:left-0 after:h-0.5 after:bg-val-red after:transition-all after:duration-300',
          isActive ? 'after:w-full' : 'after:w-0 hover:after:w-full',
        ].join(' ')
      }
    >
      {label}
      {badge ? (
        <span className="ml-1.5 inline-flex h-4 min-w-4 items-center justify-center bg-val-red px-1 align-middle font-display text-[10px] font-bold leading-none text-white">
          {badge}
        </span>
      ) : null}
    </NavLink>
  )
}

function FooterColumn({ title, links }: { title: string; links: { to: string; label: string }[] }) {
  return (
    <div>
      <h4 className="mb-3.5 text-[11px] font-bold uppercase tracking-[0.14em] text-val-white">
        <span className="mr-2 text-val-red">-</span>
        {title}
      </h4>
      {links.map((l) => (
        <Link
          key={l.to}
          to={l.to}
          className="block py-[5px] text-[13px] text-val-muted transition-colors hover:text-val-white"
        >
          {l.label}
        </Link>
      ))}
    </div>
  )
}

export default function Layout() {
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const [open, setOpen] = useState(false)
  const [inviteCount, setInviteCount] = useState(0)
  const [sherlockOpen, setSherlockOpen] = useState(false)
  const isLogin = pathname === '/login'
  const user = session.get()
  const signedIn = Boolean(user)
  const isAdmin = user?.role === 'Admin'
  const links = !signedIn
    ? publicLinks
    : isAdmin
      ? [...publicLinks, ...playerLinks, ...adminLinks]
      : [...publicLinks, ...playerLinks]

  useEffect(() => {
    if (!signedIn) {
      setInviteCount(0)
      return
    }
    let alive = true
    const load = () => {
      listMyInvites()
        .then((list) => {
          if (alive) setInviteCount(list.filter((invite) => invite.status === 'Pending').length)
        })
        .catch(() => {
          if (alive) setInviteCount(0)
        })
    }
    load()
    window.addEventListener(INVITES_CHANGED, load)
    return () => {
      alive = false
      window.removeEventListener(INVITES_CHANGED, load)
    }
  }, [signedIn])

  useEffect(() => {
    if (!sherlockOpen) return
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setSherlockOpen(false)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [sherlockOpen])

  const footerColumns = [
    { title: 'Play', links: publicLinks.map((l) => ({ to: l.to, label: l.label })) },
    signedIn
      ? { title: 'Account', links: playerLinks.map((l) => ({ to: l.to, label: l.label })) }
      : {
          title: 'Account',
          links: [
            { to: '/login', label: 'Sign in' },
            { to: '/register', label: 'Create account' },
          ],
        },
    { title: 'Help', links: [{ to: '/contact', label: 'Contact' }] },
    ...(isAdmin
      ? [{ title: 'Admin', links: adminLinks.map((l) => ({ to: l.to, label: l.label })) }]
      : []),
  ]

  const footerGrid =
    footerColumns.length > 3
      ? 'md:grid-cols-[1.4fr_1fr_1fr_1fr_1fr]'
      : footerColumns.length > 2
        ? 'md:grid-cols-[1.4fr_1fr_1fr_1fr]'
        : 'md:grid-cols-[1.4fr_1fr_1fr]'

  return (
    <div className="flex min-h-screen flex-col">
      <header className="sticky top-0 z-30 border-b border-white/10 bg-ink/80 backdrop-blur-xl">
        <div className="mx-auto flex h-20 max-w-7xl items-center gap-12 px-6">
          <Link to="/" className="flex items-baseline gap-2" onClick={() => setOpen(false)}>
            <span className={`${wordmark} text-[26px] text-val-white`}>VALORANT</span>
            <span className={`${wordmark} text-[26px] text-val-red [text-shadow:none]`}>5V5</span>
          </Link>

          <nav className="hidden items-center gap-7 md:flex">
            {links.map((l) => (
              <NavItem key={l.to} {...l} badge={l.to === '/invites' ? inviteCount : undefined} />
            ))}
          </nav>

          <div className="ml-auto flex items-center gap-5">
            {signedIn ? (
              <div className="flex items-center gap-4">
                <span className="hidden text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted sm:inline">
                  {user?.userName}
                </span>
                <button
                  onClick={async () => {
                    await logout()
                    navigate('/login')
                  }}
                  className="font-display text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted transition-colors hover:text-val-red"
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
              className="flex h-10 w-10 flex-col items-center justify-center gap-1.5 border border-white/10 md:hidden"
            >
              <span className="h-px w-4 bg-val-white" />
              <span className="h-px w-4 bg-val-white" />
              <span className="h-px w-4 bg-val-white" />
            </button>
          </div>
        </div>

        {open && (
          <nav className="border-t border-white/10 bg-ink px-6 py-4 md:hidden">
            <div className="flex flex-col gap-4">
              {links.map((l) => (
                <NavItem key={l.to} {...l} badge={l.to === '/invites' ? inviteCount : undefined} />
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

      <footer className="mt-24 border-t border-line">
        <div className="mx-auto max-w-7xl px-6">
          <div className={`grid gap-10 py-14 sm:grid-cols-2 ${footerGrid}`}>
            <div>
              <div className="flex items-baseline gap-2">
                <span className={`${wordmark} text-[22px] text-val-white`}>VALORANT</span>
                <span className={`${wordmark} text-[22px] text-val-red [text-shadow:none]`}>5V5</span>
              </div>
              <p className="mt-3 max-w-[280px] text-[13px] leading-relaxed text-val-muted">
                Community tournaments - built by players
              </p>
            </div>

            {footerColumns.map((col) => (
              <FooterColumn key={col.title} title={col.title} links={col.links} />
            ))}
          </div>

          <div className="flex flex-col gap-3 border-t border-white/10 py-5 text-[11px] font-bold uppercase tracking-[0.14em] text-val-muted/70 sm:flex-row sm:items-center sm:justify-between">
            <p>&copy; 2026 Valorant 5v5. All rights reserved.</p>
            <div>
              <p>
                Developed by{' '}
                <button
                  type="button"
                  onClick={() => setSherlockOpen((v) => !v)}
                  aria-expanded={sherlockOpen}
                  aria-controls="sherlock-contact"
                  className="font-display tracking-[0.18em] text-val-white underline decoration-val-red underline-offset-4 transition-colors hover:text-val-red focus-visible:text-val-red"
                >
                  SHERLOCK
                </button>
              </p>
              {sherlockOpen && (
                <div
                  id="sherlock-contact"
                  className="mt-3 w-full min-w-[260px] max-w-[340px] border border-line bg-surface px-4 py-3"
                >
                  <p className="font-display text-[11px] font-bold uppercase tracking-[0.14em] text-val-white">
                    Feel free to contact me
                  </p>
                  <a
                    href={'mailto:' + CONTACT_EMAIL}
                    className="mt-1.5 block break-all text-[12px] normal-case text-val-red hover:underline"
                  >
                    {CONTACT_EMAIL}
                  </a>
                </div>
              )}
            </div>
          </div>
        </div>
      </footer>
    </div>
  )
}
