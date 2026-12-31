import { useEffect, useRef, useState } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { logout } from '../api/auth'
import { listMyInvites } from '../api/teams'
import { openTicketCount, TICKETS_CHANGED } from '../api/tickets'
import { session, useSession } from '../lib/session'
import { useAdminScope } from '../lib/adminScope'
import { Button } from './ui'
import Toasts from './Toasts'
import { CONTACT_EMAIL, CONTACT_WHATSAPP } from '../pages/ContactPage'

// Fired by the invites page after accepting, declining or cancelling, so the
// nav badge refreshes without polling.
export const INVITES_CHANGED = 'vt:invites-changed'

// A new invite while the tab stays open shows up on the next token
// refresh (pendingInvitesCount, verified below), on INVITES_CHANGED, or
// on the invites page itself. The focus refresh is only a backstop, so
// it is throttled hard: at 45s, a thousand signed-in spectators coming
// back to the tab were a thousand invites-list requests a minute for a
// badge that rarely changes.
const INVITE_FOCUS_REFRESH_MS = 10 * 60_000

const publicLinks = [
  { to: '/', label: 'Home', end: true },
  { to: '/tournaments', label: 'Tournaments', end: false },
]

// My team is public: signed out, the page itself explains that signing in is
// what shows a team, so the tab is not hidden from visitors.
const myTeamLink = { to: '/team', label: 'My team', end: false }

// Navbar groups. The footer keeps using publicLinks/playerLinks/adminLinks
// above, so its columns are unaffected by how the bar is arranged.
const primaryLinks = [
  { to: '/tournaments', label: 'Tournaments', end: false },
  myTeamLink,
]

const invitesLink = { to: '/invites', label: 'Invites', end: false }

const secondaryLinks = [
  { to: '/contact#host', label: 'Host', end: false },
  { to: '/feedback', label: 'Feedback', end: false },
]

const profileLink = { to: '/profile', label: 'Profile', end: false }

const playerLinks = [
  { to: '/invites', label: 'Invites', end: false },
  { to: '/profile', label: 'Profile', end: false },
  { to: '/support', label: 'Support', end: false },
]

const supportLink = { to: '/support', label: 'Support', end: false }

const adminLinks = [
  { to: '/admin/tournaments', label: 'Manage', end: false },
  { to: '/admin/players', label: 'Players', end: false },
  { to: '/admin/tickets', label: 'Tickets', end: false },
  { to: '/admin/maps', label: 'Maps', end: false },
  { to: '/admin/admins', label: 'Admins', end: false },
]

const wordmark =
  'font-display font-bold uppercase leading-none tracking-[0.08em] [text-shadow:3px_3px_0_var(--color-val-red)]'

// Browser-tab title per route; detail pages get a generic section title.
function pageTitle(pathname: string): string {
  if (pathname === '/') return 'Clutched — Valorant 5v5 Tournaments'
  if (/^\/matches\/[^/]+\/veto/.test(pathname)) return 'Map veto — Clutched'
  if (pathname.startsWith('/matches/')) return 'Match — Clutched'
  if (/^\/tournaments\/[^/]+/.test(pathname)) return 'Tournament — Clutched'
  if (pathname.startsWith('/support/guest')) return 'Support ticket — Clutched'
  const titles: Record<string, string> = {
    '/tournaments': 'Tournaments — Clutched',
    '/team': 'My team — Clutched',
    '/invites': 'Invites — Clutched',
    '/profile': 'Profile — Clutched',
    '/contact': 'Contact — Clutched',
    '/feedback': 'Feedback — Clutched',
    '/support': 'Support — Clutched',
    '/login': 'Sign in — Clutched',
    '/register': 'Register — Clutched',
    '/forgot-password': 'Forgot password — Clutched',
    '/reset-password': 'Reset password — Clutched',
    '/admin/tournaments': 'Manage tournaments — Clutched',
    '/admin/players': 'Players — Clutched',
    '/admin/tickets': 'Tickets — Clutched',
    '/admin/maps': 'Maps — Clutched',
    '/admin/admins': 'Admins — Clutched',
  }
  return titles[pathname] ?? 'Clutched — Valorant 5v5 Tournaments'
}

function NavItem({
  to,
  label,
  end,
  badge,
  quiet,
  onClick,
}: {
  to: string
  label: string
  end: boolean
  badge?: number
  quiet?: boolean
  onClick?: () => void
}) {
  return (
    <NavLink
      to={to}
      end={end}
      onClick={onClick}
      className={({ isActive }) =>
        [
          'relative whitespace-nowrap py-1.5 font-semibold uppercase tracking-[0.08em] transition-colors',
          quiet ? 'text-xs' : 'text-[13px]',
          isActive
            ? 'text-val-white'
            : quiet
              ? 'text-val-muted/70 hover:text-val-white'
              : 'text-val-muted hover:text-val-white',
          'after:absolute after:-bottom-0.5 after:left-0 after:h-0.5 after:bg-val-red after:transition-all after:duration-300',
          isActive ? 'after:w-full' : 'after:w-0 hover:after:w-full',
        ].join(' ')
      }
    >
      {label}
      <NavBadge count={badge} />
    </NavLink>
  )
}

function NavBadge({ count }: { count?: number }) {
  if (!count) return null
  return (
    <span className="ml-1.5 inline-flex h-4 min-w-4 items-center justify-center bg-val-red px-1 align-middle text-xs font-semibold leading-none text-white">
      {count}
    </span>
  )
}

const menuItemClass = (isActive: boolean) =>
  [
    'flex w-full items-center px-4 py-2.5 text-left text-xs font-semibold uppercase tracking-[0.08em] transition-colors',
    isActive ? 'bg-val-red/15 text-val-white' : 'text-val-muted hover:bg-white/[0.04] hover:text-val-white',
  ].join(' ')

function MenuLink({
  to,
  label,
  badge,
  onSelect,
}: {
  to: string
  label: string
  badge?: number
  onSelect: () => void
}) {
  return (
    <NavLink to={to} role="menuitem" onClick={onSelect} className={({ isActive }) => menuItemClass(isActive)}>
      {label}
      <NavBadge count={badge} />
    </NavLink>
  )
}

// One navbar dropdown. The parent owns which menu is open so only one shows
// at a time; this handles outside click and Escape (refocusing the trigger).
function NavDropdown({
  id,
  label,
  active,
  open,
  onOpenChange,
  children,
}: {
  id: string
  label: React.ReactNode
  active?: boolean
  open: boolean
  onOpenChange: (open: boolean) => void
  children: React.ReactNode
}) {
  const wrapRef = useRef<HTMLDivElement | null>(null)
  const triggerRef = useRef<HTMLButtonElement | null>(null)

  useEffect(() => {
    if (!open) return
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onOpenChange(false)
        triggerRef.current?.focus()
      }
    }
    const onDown = (event: MouseEvent) => {
      if (wrapRef.current && !wrapRef.current.contains(event.target as Node)) {
        onOpenChange(false)
      }
    }
    window.addEventListener('keydown', onKey)
    document.addEventListener('mousedown', onDown)
    return () => {
      window.removeEventListener('keydown', onKey)
      document.removeEventListener('mousedown', onDown)
    }
  }, [open, onOpenChange])

  const highlighted = active || open
  return (
    <div ref={wrapRef} className="relative">
      <button
        ref={triggerRef}
        type="button"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={id}
        onClick={() => onOpenChange(!open)}
        className={[
          'relative flex items-center gap-1.5 whitespace-nowrap py-1.5 text-xs font-semibold uppercase tracking-[0.08em] transition-colors',
          highlighted ? 'text-val-white' : 'text-val-muted hover:text-val-white',
          'after:absolute after:-bottom-0.5 after:left-0 after:h-0.5 after:bg-val-red after:transition-all after:duration-300',
          highlighted ? 'after:w-full' : 'after:w-0 hover:after:w-full',
        ].join(' ')}
      >
        {label}
        <svg
          aria-hidden="true"
          viewBox="0 0 10 6"
          className={`h-1.5 w-2.5 shrink-0 text-val-red transition-transform duration-200 ${open ? 'rotate-180' : ''}`}
          fill="none"
          stroke="currentColor"
          strokeWidth="1.8"
        >
          <path d="M1 1l4 4 4-4" />
        </svg>
      </button>
      {open && (
        <div
          id={id}
          role="menu"
          className="panel cut-tl-br absolute right-0 top-full z-40 mt-3 min-w-[180px] border border-line py-1.5"
        >
          {children}
        </div>
      )}
    </div>
  )
}

function MobileGroup({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="flex flex-col gap-3">
      <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-red">
        {title}
      </p>
      {children}
    </div>
  )
}

function FooterColumn({ title, links }: { title: string; links: { to: string; label: string }[] }) {
  return (
    <div>
      <h4 className="mb-3.5 text-xs font-semibold uppercase tracking-[0.08em] text-val-white">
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
  const [openMenu, setOpenMenu] = useState<'admin' | 'account' | null>(null)
  const [inviteCount, setInviteCount] = useState(0)
  const [ticketCount, setTicketCount] = useState(0)
  const [sherlockOpen, setSherlockOpen] = useState(false)
  const sherlockWrapRef = useRef<HTMLDivElement | null>(null)
  const sherlockButtonRef = useRef<HTMLButtonElement | null>(null)
  const isLogin = pathname === '/login'

  useEffect(() => {
    document.title = pageTitle(pathname)
  }, [pathname])
  const user = useSession()
  const signedIn = Boolean(user)
  const { isMainAdmin, tournamentIds } = useAdminScope()
  // A tournament admin gets Manage, Players and Tickets (scoped to their
  // tournaments by the API): maps, feedback and adding a main admin stay
  // with a main admin.
  const managesAny = isMainAdmin || tournamentIds.length > 0
  const staffLinks = isMainAdmin ? adminLinks : adminLinks.slice(0, 3)
  // A main admin is barred from playing, so My team and Invites are
  // dead ends for them; hide both (desktop bar and mobile menu share
  // this list). A tournament admin only cannot play in their own
  // tournament, so they keep both. Signed out, My team stays: the
  // page itself explains that signing in is what shows a team.
  // isMainAdmin comes straight from the session role, so there is no
  // scope fetch to wait for before this settles.
  const barPrimaryLinks = isMainAdmin
    ? primaryLinks.filter((l) => l !== myTeamLink)
    : signedIn
      ? [...primaryLinks, invitesLink]
      : primaryLinks

  // Any navigation closes the dropdowns and the mobile menu.
  const [lastPathname, setLastPathname] = useState(pathname)
  if (pathname !== lastPathname) {
    setLastPathname(pathname)
    setOpenMenu(null)
    setOpen(false)
  }

  const signOut = async () => {
    setOpenMenu(null)
    setOpen(false)
    const startedForId = user?.id
    await logout()
    // If another tab signed someone else in meanwhile, stay where we are.
    if (!session.get() || session.get()?.id === startedForId) navigate('/login')
  }

  const userId = user?.id
  // The session carries the pending count from login/refresh, so a player
  // with no invites does not pay for the invites list on every sign-in
  // just to light a badge with zero. Undefined is a session stored before
  // the flag existed: unknown, so it fetches as it always did.
  const pendingInvitesCount = user?.pendingInvitesCount
  const inviteAttemptRef = useRef(0)
  const inviteSeededForRef = useRef<string | undefined>(undefined)
  // Same owner guard as the ticket badge below: another account's count
  // must not linger across a sign-out or account switch, and the new
  // account's badge seeds from its session flag in the same render.
  const [inviteCountOwner, setInviteCountOwner] = useState<string | undefined>(undefined)
  if (userId !== inviteCountOwner) {
    setInviteCountOwner(userId)
    setInviteCount(pendingInvitesCount ?? 0)
  }
  const shownInviteCount = userId && !isMainAdmin ? inviteCount : 0

  useEffect(() => {
    // A main admin cannot play, so they are never invited: no seed fetch,
    // no focus refresh, no badge to keep current. (The render-phase owner
    // guard above already seeded the count; pin it to zero here in case a
    // stale session flag carried one.)
    if (!userId || isMainAdmin) {
      setInviteCount(0)
      inviteAttemptRef.current = 0
      inviteSeededForRef.current = undefined
      return
    }
    let alive = true
    const load = () => {
      inviteAttemptRef.current = Date.now()
      listMyInvites()
        .then(({ invites: list }) => {
          if (alive && session.get()?.id === userId)
            setInviteCount(
              list.filter(
                (invite) =>
                  invite.status === 'Pending' && new Date(invite.expiresAt) > new Date(),
              ).length,
            )
        })
        .catch(() => {
          if (alive && session.get()?.id === userId) setInviteCount(0)
        })
    }
    // Seed from the session flag; only a nonzero (or unknown) count earns
    // the verifying fetch. The seed counts as the last attempt, so a
    // focus moments after sign-in does not fetch what login just told us.
    // A count that changes later (a token refresh saw a new invite, or
    // the last one expire) always verifies: the refresh may have been
    // computed before a local accept, and the list is the authority.
    const firstForUser = inviteSeededForRef.current !== userId
    inviteSeededForRef.current = userId
    setInviteCount(pendingInvitesCount ?? 0)
    inviteAttemptRef.current = Date.now()
    if (!firstForUser || pendingInvitesCount === undefined || pendingInvitesCount > 0)
      load()
    const onFocus = () => {
      if (Date.now() - inviteAttemptRef.current < INVITE_FOCUS_REFRESH_MS) return
      load()
    }
    window.addEventListener('focus', onFocus)
    window.addEventListener(INVITES_CHANGED, load)
    return () => {
      alive = false
      window.removeEventListener('focus', onFocus)
      window.removeEventListener(INVITES_CHANGED, load)
    }
  }, [userId, isMainAdmin, pendingInvitesCount])

  // Open-ticket badge for staff: fetched once when the account or scope
  // changes, then only when a ticket action fires TICKETS_CHANGED. No polling.
  // Signed out, scope lost or account switched: the previous
  // account's count must not linger on the Admin button.
  const [ticketCountOwner, setTicketCountOwner] = useState<string | undefined>(undefined)
  if (userId !== ticketCountOwner) {
    setTicketCountOwner(userId)
    setTicketCount(0)
  }
  const shownTicketCount = userId && managesAny ? ticketCount : 0

  useEffect(() => {
    if (!userId || !managesAny) return
    let alive = true
    const load = () => {
      openTicketCount()
        .then((count) => {
          if (alive && session.get()?.id === userId) setTicketCount(count)
        })
        .catch(() => {
          if (alive) setTicketCount(0)
        })
    }
    load()
    window.addEventListener(TICKETS_CHANGED, load)
    return () => {
      alive = false
      window.removeEventListener(TICKETS_CHANGED, load)
    }
  }, [userId, managesAny])

  const closeSherlock = () => {
    setSherlockOpen(false)
    sherlockButtonRef.current?.focus()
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

  const footerColumns = [
    { title: 'Play', links: publicLinks.map((l) => ({ to: l.to, label: l.label })) },
    signedIn
      ? {
          title: 'Account',
          // Same main-admin rule as the bar: no My team / Invites.
          links: (isMainAdmin
            ? playerLinks.filter((l) => l.to !== '/invites')
            : [myTeamLink, ...playerLinks]
          ).map((l) => ({ to: l.to, label: l.label })),
        }
      : {
          title: 'Account',
          links: [
            { to: '/login', label: 'Sign in' },
            { to: '/register', label: 'Create account' },
          ],
        },
    {
      title: 'Help',
      links: [
        { to: '/support', label: 'Support' },
        { to: '/contact', label: 'Contact' },
      ],
    },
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
            <span className={`${wordmark} text-[26px] text-val-white`}>Clutched</span>
          </Link>

          <nav aria-label="Primary" className="hidden items-center gap-4 md:flex lg:gap-7">
            {barPrimaryLinks.map((l) => (
              <NavItem key={l.to} {...l} badge={l.to === '/invites' ? shownInviteCount : undefined} />
            ))}
          </nav>

          <div className="ml-auto flex items-center gap-4 lg:gap-6">
            <nav aria-label="Secondary" className="hidden items-center gap-4 md:flex lg:gap-6">
              {secondaryLinks.map((l) => (
                <NavItem key={l.to} {...l} quiet />
              ))}
              {!signedIn && <NavItem {...supportLink} quiet />}
            </nav>

            {signedIn && isMainAdmin ? (
              <div className="hidden md:block">
                <NavDropdown
                  id="admin-menu"
                  label={
                    <span>
                      Admin
                      <NavBadge count={shownTicketCount} />
                    </span>
                  }
                  active={pathname.startsWith('/admin')}
                  open={openMenu === 'admin'}
                  onOpenChange={(next) => setOpenMenu(next ? 'admin' : null)}
                >
                  {adminLinks.map((l) => (
                    <MenuLink
                      key={l.to}
                      to={l.to}
                      label={l.label}
                      badge={l.to === '/admin/tickets' ? shownTicketCount : undefined}
                      onSelect={() => setOpenMenu(null)}
                    />
                  ))}
                </NavDropdown>
              </div>
            ) : signedIn && managesAny ? (
              <div className="hidden items-center gap-4 md:flex lg:gap-6">
                {staffLinks.map((l) => (
                  <NavItem
                    key={l.to}
                    {...l}
                    badge={l.to === '/admin/tickets' && managesAny ? shownTicketCount : undefined}
                  />
                ))}
              </div>
            ) : null}

            {signedIn ? (
              <NavDropdown
                id="account-menu"
                label={
                  <span className="max-w-[90px] truncate sm:max-w-[130px] lg:max-w-[170px]">
                    {user?.userName}
                  </span>
                }
                active={pathname === '/profile' || pathname.startsWith('/profile/')}
                open={openMenu === 'account'}
                onOpenChange={(next) => setOpenMenu(next ? 'account' : null)}
              >
                <MenuLink to={profileLink.to} label={profileLink.label} onSelect={() => setOpenMenu(null)} />
                <MenuLink to={supportLink.to} label={supportLink.label} onSelect={() => setOpenMenu(null)} />
                <button
                  type="button"
                  role="menuitem"
                  onClick={() => void signOut()}
                  className={menuItemClass(false) + ' hover:text-val-red'}
                >
                  Sign out
                </button>
              </NavDropdown>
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
              aria-expanded={open}
              className="cut-tr flex h-10 w-10 flex-col items-center justify-center gap-1.5 border border-white/15 bg-white/[0.03] transition-colors hover:border-val-red/60 md:hidden"
            >
              <span className="h-px w-4 bg-val-white" />
              <span className="h-px w-4 bg-val-white" />
              <span className="h-px w-4 bg-val-white" />
            </button>
          </div>
        </div>

        {open && (
          <nav aria-label="Mobile" className="border-t border-white/10 bg-ink px-6 py-5 md:hidden">
            <div className="flex flex-col gap-6">
              <MobileGroup title="Play">
                {barPrimaryLinks.map((l) => (
                  <NavItem
                    key={l.to}
                    {...l}
                    badge={l.to === '/invites' ? shownInviteCount : undefined}
                    onClick={() => setOpen(false)}
                  />
                ))}
              </MobileGroup>
              <MobileGroup title="More">
                {secondaryLinks.map((l) => (
                  <NavItem key={l.to} {...l} quiet onClick={() => setOpen(false)} />
                ))}
              </MobileGroup>
              {signedIn && managesAny && (
                <MobileGroup title="Admin">
                  {staffLinks.map((l) => (
                    <NavItem
                      key={l.to}
                      {...l}
                      badge={l.to === '/admin/tickets' && managesAny ? shownTicketCount : undefined}
                      onClick={() => setOpen(false)}
                    />
                  ))}
                </MobileGroup>
              )}
              <MobileGroup title="Account">
                {signedIn ? (
                  <>
                    <NavItem {...profileLink} onClick={() => setOpen(false)} />
                    <NavItem {...supportLink} onClick={() => setOpen(false)} />
                    <button
                      type="button"
                      onClick={() => void signOut()}
                      className="py-1.5 text-left text-xs font-semibold uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
                    >
                      Sign out
                    </button>
                  </>
                ) : (
                  <>
                    <NavItem {...supportLink} onClick={() => setOpen(false)} />
                    <Button to="/login" size="sm" variant="ghost">
                      Sign in
                    </Button>
                  </>
                )}
              </MobileGroup>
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
                <span className={`${wordmark} text-[22px] text-val-white`}>Clutched</span>
              </div>
              <p className="mt-3 max-w-[280px] text-[13px] leading-relaxed text-val-muted">
                Community tournaments - built by players
              </p>
            </div>

            {footerColumns.map((col) => (
              <FooterColumn key={col.title} title={col.title} links={col.links} />
            ))}
          </div>

          <div className="flex flex-col gap-3 border-t border-white/10 py-5 text-xs font-semibold uppercase text-val-muted/70 sm:flex-row sm:items-center sm:justify-between">
            <p>&copy; 2026 Clutched. All rights reserved.</p>
            <div ref={sherlockWrapRef} className="relative">
              <p>
                Developed by{' '}
                <button
                  ref={sherlockButtonRef}
                  type="button"
                  onClick={() => setSherlockOpen((v) => !v)}
                  aria-expanded={sherlockOpen}
                  aria-controls="sherlock-contact"
                  className="tracking-[0.08em] text-val-white underline decoration-val-red underline-offset-4 transition-colors hover:text-val-red focus-visible:text-val-red"
                >
                  SHERLOCK
                </button>
              </p>
              {sherlockOpen && (
                <div
                  id="sherlock-contact"
                  className="panel cut-tl-br absolute bottom-full right-0 z-40 mb-3 w-[300px] max-w-[calc(100vw-3rem)] border border-line p-4 text-left font-normal normal-case tracking-normal"
                >
                  <p className="text-xs font-semibold uppercase tracking-[0.08em] text-val-red">
                    Feel free to contact me
                  </p>
                  <a
                    href={'mailto:' + CONTACT_EMAIL}
                    className="cut-btn mt-3 flex h-[36px] items-center justify-center bg-val-red px-3 text-[13px] text-white transition-colors hover:bg-val-red-dark"
                  >
                    {CONTACT_EMAIL}
                  </a>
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
      <Toasts />
    </div>
  )
}
