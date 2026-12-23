import { useEffect, useRef, useState } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { logout } from '../api/auth'
import { listMyInvites } from '../api/teams'
import { useSession } from '../lib/session'
import { useAdminScope } from '../lib/adminScope'
import { Button } from './ui'
import { CONTACT_EMAIL, CONTACT_WHATSAPP } from '../pages/ContactPage'

// Fired by the invites page after accepting, declining or cancelling, so the
// nav badge refreshes without polling.
export const INVITES_CHANGED = 'vt:invites-changed'

const publicLinks = [
  { to: '/', label: 'Home', end: true },
  { to: '/tournaments', label: 'Tournaments', end: false },
]

// My team is public: signed out, the page itself explains that signing in is
// what shows a team, so the tab is not hidden from visitors.
const myTeamLink = { to: '/team', label: 'My team', end: false }

const publicNavLinks = [
  ...publicLinks,
  { to: '/contact#host', label: 'Host', end: false },
  { to: '/feedback', label: 'Feedback', end: false },
  myTeamLink,
]

const playerLinks = [
  { to: '/invites', label: 'Invites', end: false },
  { to: '/profile', label: 'Profile', end: false },
]

const adminLinks = [
  { to: '/admin/tournaments', label: 'Manage', end: false },
  { to: '/admin/maps', label: 'Maps', end: false },
  { to: '/admin/admins', label: 'Admins', end: false },
]

const wordmark =
  'font-display font-bold uppercase leading-none tracking-[0.06em] [text-shadow:3px_3px_0_var(--color-val-red)]'

function NavItem({
  to,
  label,
  end,
  badge,
  onClick,
}: {
  to: string
  label: string
  end: boolean
  badge?: number
  onClick?: () => void
}) {
  return (
    <NavLink
      to={to}
      end={end}
      onClick={onClick}
      className={({ isActive }) =>
        [
          'relative whitespace-nowrap py-1.5 font-display text-[12px] font-bold uppercase tracking-[0.14em] transition-colors',
          isActive ? 'text-val-white' : 'text-val-muted hover:text-val-white',
          'after:absolute after:-bottom-0.5 after:left-0 after:h-0.5 after:bg-val-red after:transition-all after:duration-300',
          isActive ? 'after:w-full' : 'after:w-0 hover:after:w-full',
        ].join(' ')
      }
    >
      {label}
      {badge ? (
        <span className="ml-1.5 inline-flex h-4 min-w-4 items-center justify-center bg-val-red px-1 align-middle font-display text-[12px] font-bold leading-none text-white">
          {badge}
        </span>
      ) : null}
    </NavLink>
  )
}

function FooterColumn({ title, links }: { title: string; links: { to: string; label: string }[] }) {
  return (
    <div>
      <h4 className="mb-3.5 text-[12px] font-bold uppercase tracking-[0.14em] text-val-white">
        <span className="mr-2 text-val-red">-</span>
        {title}
      </h4>
      {links.map((l) => (
        <Link
          key={l.to}
          to={l.to}
          className="block py-[5px] text-[13px] text-val-muted transition-all hover:translate-x-0.5 hover:text-val-white"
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
  const [copied, setCopied] = useState(false)
  const sherlockWrapRef = useRef<HTMLDivElement | null>(null)
  const sherlockButtonRef = useRef<HTMLButtonElement | null>(null)
  const copyTimer = useRef<number | null>(null)
  const isLogin = pathname === '/login'
  const user = useSession()
  const signedIn = Boolean(user)
  const { isMainAdmin, tournamentIds } = useAdminScope()
  // A tournament admin gets the Manage tab and nothing else: maps, feedback and
  // adding a main admin stay with a main admin.
  const managesAny = isMainAdmin || tournamentIds.length > 0
  const staffLinks = isMainAdmin ? adminLinks : adminLinks.slice(0, 1)
  const links = !signedIn
    ? publicNavLinks
    : managesAny
      ? [...publicNavLinks, ...playerLinks, ...staffLinks]
      : [...publicNavLinks, ...playerLinks]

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

  const closeSherlock = () => {
    setSherlockOpen(false)
    sherlockButtonRef.current?.focus()
  }

  const copyEmail = async () => {
    try {
      await navigator.clipboard.writeText(CONTACT_EMAIL)
    } catch {
      const area = document.createElement('textarea')
      area.value = CONTACT_EMAIL
      area.setAttribute('readonly', '')
      area.style.position = 'fixed'
      area.style.opacity = '0'
      document.body.appendChild(area)
      area.select()
      document.execCommand('copy')
      document.body.removeChild(area)
    }
    setCopied(true)
    if (copyTimer.current) window.clearTimeout(copyTimer.current)
    copyTimer.current = window.setTimeout(() => setCopied(false), 1600)
  }

  useEffect(() => {
    if (!sherlockOpen) return
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') closeSherlock()
    }
    const onDown = (event: MouseEvent) => {
      if (sherlockWrapRef.current && !sherlockWrapRef.current.contains(event.target as Node)) {
        setSherlockOpen(false)
      }
    }
    window.addEventListener('keydown', onKey)
    document.addEventListener('mousedown', onDown)
    return () => {
      window.removeEventListener('keydown', onKey)
      document.removeEventListener('mousedown', onDown)
    }
  }, [sherlockOpen])

  useEffect(
    () => () => {
      if (copyTimer.current) window.clearTimeout(copyTimer.current)
    },
    [],
  )

  const footerColumns = [
    { title: 'Play', links: publicLinks.map((l) => ({ to: l.to, label: l.label })) },
    signedIn
      ? { title: 'Account', links: [myTeamLink, ...playerLinks].map((l) => ({ to: l.to, label: l.label })) }
      : {
          title: 'Account',
          links: [
            { to: '/login', label: 'Sign in' },
            { to: '/register', label: 'Create account' },
          ],
        },
    { title: 'Help', links: [{ to: '/contact', label: 'Contact' }] },
    ...(managesAny
      ? [{ title: 'Admin', links: staffLinks.map((l) => ({ to: l.to, label: l.label })) }]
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
      <header className="sticky top-0 z-30 border-b border-white/10 bg-gradient-to-b from-ink-2/95 to-ink/85 shadow-[0_12px_36px_rgba(0,0,0,0.45)] backdrop-blur-xl after:absolute after:inset-x-0 after:bottom-0 after:h-px after:bg-gradient-to-r after:from-transparent after:via-val-red/60 after:to-transparent">
        <div className="mx-auto flex h-20 max-w-7xl items-center gap-4 px-6 lg:gap-12">
          <Link to="/" className="flex items-baseline gap-2" onClick={() => setOpen(false)}>
            <span className={`${wordmark} text-[26px] text-val-white`}>VALORANT</span>
            <span className={`${wordmark} text-[26px] text-val-red [text-shadow:none]`}>5V5</span>
          </Link>

          <nav className="hidden items-center gap-4 md:flex lg:gap-7">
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
              className="cut-tr flex h-10 w-10 flex-col items-center justify-center gap-1.5 border border-white/15 bg-white/[0.03] transition-colors hover:border-val-red/60 md:hidden"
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
                <NavItem
                  key={l.to}
                  {...l}
                  badge={l.to === '/invites' ? inviteCount : undefined}
                  onClick={() => setOpen(false)}
                />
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

      <footer className="relative mt-24 border-t border-line bg-gradient-to-b from-ink-2/70 to-ink-deep before:absolute before:inset-x-0 before:top-0 before:h-px before:bg-gradient-to-r before:from-transparent before:via-val-red/50 before:to-transparent">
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

          <div className="flex flex-col gap-3 border-t border-white/10 py-5 text-[12px] font-bold uppercase text-val-muted/70 sm:flex-row sm:items-center sm:justify-between">
            <p>&copy; 2026 Valorant 5v5. All rights reserved.</p>
            <div ref={sherlockWrapRef} className="relative">
              <p>
                Developed by{' '}
                <button
                  ref={sherlockButtonRef}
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
                  className="panel cut-tl-br absolute bottom-full right-0 z-40 mb-3 w-[300px] max-w-[calc(100vw-3rem)] border border-line p-4 text-left font-normal normal-case tracking-normal"
                >
                  <p className="font-display text-[12px] font-bold uppercase tracking-[0.14em] text-val-red">
                    Feel free to contact me
                  </p>
                  <a
                    href={'mailto:' + CONTACT_EMAIL}
                    className="cut-btn mt-3 flex h-[36px] items-center justify-center bg-val-red px-3 text-[13px] text-white transition-colors hover:bg-val-red-dark"
                  >
                    {CONTACT_EMAIL}
                  </a>
                  <button
                    type="button"
                    onClick={() => void copyEmail()}
                    className="cut-tr mt-2 h-[32px] w-full border border-line font-display text-[12px] font-bold uppercase tracking-[0.12em] text-val-muted transition-colors hover:border-val-red hover:text-val-red"
                  >
                    {copied ? 'Copied' : 'Copy'}
                  </button>
                  <a
                    href={'https://wa.me/2' + CONTACT_WHATSAPP}
                    target="_blank"
                    rel="noreferrer"
                    className="cut-btn mt-2 flex h-[36px] items-center justify-center bg-val-red px-3 text-[13px] text-white transition-colors hover:bg-val-red-dark"
                  >
                    WhatsApp {CONTACT_WHATSAPP}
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
