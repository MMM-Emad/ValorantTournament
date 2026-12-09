# ===========================================================================
# Valorant 5v5 - frontend setup v6 (Windows PowerShell)
# Save this as setup-frontend.ps1 in the REPO ROOT (next to the .sln) and run:
#     powershell -ExecutionPolicy Bypass -File setup-frontend.ps1
# Writes every client file, then installs packages. Safe to re-run.
# ===========================================================================

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path "client" | Out-Null
Set-Location client
New-Item -ItemType Directory -Force -Path "public" | Out-Null

Set-Content -Path 'README.md' -Encoding utf8 -Value @'
# React + TypeScript + Vite

This template provides a minimal setup to get React working in Vite with HMR and some Oxlint rules.

Currently, two official plugins are available:

- [@vitejs/plugin-react](https://github.com/vitejs/vite-plugin-react/blob/main/packages/plugin-react) uses [Oxc](https://oxc.rs)
- [@vitejs/plugin-react-swc](https://github.com/vitejs/vite-plugin-react/blob/main/packages/plugin-react-swc) uses [SWC](https://swc.rs/)

## React Compiler

The React Compiler is not enabled on this template because of its impact on dev & build performances. To add it, see [this documentation](https://react.dev/learn/react-compiler/installation).

## Expanding the Oxlint configuration

If you are developing a production application, we recommend enabling type-aware lint rules by installing `tsrs` and editing `.oxlintrc.json`:

```json
{
  "$schema": "./node_modules/oxlint/configuration_schema.json",
  "plugins": ["react", "typescript", "oxc"],
  "options": {
    "typeAware": true
  },
  "rules": {
    "react/rules-of-hooks": "error",
    "react/only-export-components": ["warn", { "allowConstantExport": true }]
  }
}
```

See the [Oxlint rules documentation](https://oxc.rs/docs/guide/usage/linter/rules) for the full list of rules and categories.
'@

Set-Content -Path 'index.html' -Encoding utf8 -Value @'
<!doctype html>
<html lang="en">
  <head>
    <meta charset="UTF-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>Valorant 5v5 - Tournaments</title>
    <link rel="preconnect" href="https://fonts.googleapis.com" />
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
    <link
      href="https://fonts.googleapis.com/css2?family=Anton&family=Barlow:wght@400;500;600;700&display=swap"
      rel="stylesheet"
    />
  </head>
  <body>
    <div id="root"></div>
    <script type="module" src="/src/main.tsx"></script>
  </body>
</html>
'@

Set-Content -Path 'package.json' -Encoding utf8 -Value @'
{
  "name": "vt-client",
  "private": true,
  "version": "0.0.0",
  "type": "module",
  "scripts": {
    "dev": "vite",
    "build": "tsc -b && vite build",
    "lint": "oxlint",
    "preview": "vite preview"
  },
  "dependencies": {
    "@tanstack/react-query": "^5.108.7",
    "axios": "^1.22.0",
    "react": "^19.3.1",
    "react-dom": "^19.3.1",
    "react-router-dom": "^7.18.7"
  },
  "devDependencies": {
    "@tailwindcss/vite": "^4.3.5",
    "@types/node": "^26.6.6",
    "@types/react": "^19.3.0",
    "@types/react-dom": "^19.3.0",
    "@vitejs/plugin-react": "^6.3.0",
    "oxlint": "^1.94.0",
    "tailwindcss": "^4.3.5",
    "typescript": "~7.0.2",
    "vite": "^8.4.0"
  }
}
'@

Set-Content -Path 'src\App.tsx' -Encoding utf8 -Value @'
import { Navigate, Route, Routes } from 'react-router-dom'
import Layout from './components/Layout'
import GuestOnly from './components/GuestOnly'
import ProtectedRoute from './components/ProtectedRoute'
import HomePage from './pages/HomePage'
import LoginPage from './pages/LoginPage'
import RegisterPage from './pages/RegisterPage'
import VerifyEmailPage from './pages/VerifyEmailPage'
import ForgotPasswordPage from './pages/ForgotPasswordPage'
import ResetPasswordPage from './pages/ResetPasswordPage'
import TournamentsPage from './pages/TournamentsPage'
import TournamentDetailPage from './pages/TournamentDetailPage'
import MapsPage from './pages/admin/MapsPage'
import AdminsPage from './pages/admin/AdminsPage'

export default function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="tournaments" element={<TournamentsPage />} />
        <Route path="tournaments/:slug" element={<TournamentDetailPage />} />

        <Route
          path="login"
          element={
            <GuestOnly>
              <LoginPage />
            </GuestOnly>
          }
        />
        <Route
          path="register"
          element={
            <GuestOnly>
              <RegisterPage />
            </GuestOnly>
          }
        />
        <Route path="verify-email" element={<VerifyEmailPage />} />
        <Route
          path="forgot-password"
          element={
            <GuestOnly>
              <ForgotPasswordPage />
            </GuestOnly>
          }
        />
        <Route path="reset-password" element={<ResetPasswordPage />} />

        <Route
          path="admin/maps"
          element={
            <ProtectedRoute adminOnly>
              <MapsPage />
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/admins"
          element={
            <ProtectedRoute adminOnly>
              <AdminsPage />
            </ProtectedRoute>
          }
        />

        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  )
}
'@

Set-Content -Path 'src\api\auth.ts' -Encoding utf8 -Value @'
import axios from 'axios'
import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import { session } from '../lib/session'
import type {
  AddAdminRequest,
  AuthUser,
  LoginResponse,
  OtpResult,
  RegisterRequest,
  RegisterResult,
  ResetResult,
} from '../types'

export class AuthError extends Error {
  status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'AuthError'
    this.status = status
  }
}

function toAuthError(error: unknown): AuthError {
  if (axios.isAxiosError(error)) {
    const status = error.response?.status ?? 0
    const payload = error.response?.data as { errors?: string[]; message?: string } | undefined
    const message =
      payload?.errors?.[0] ??
      payload?.message ??
      (error.code === 'ERR_NETWORK'
        ? 'Cannot reach the API. Is the backend running on http://localhost:5002?'
        : error.message)
    return new AuthError(message, status)
  }
  return new AuthError('Something went wrong.', 0)
}

async function post<T>(url: string, body?: unknown): Promise<T> {
  try {
    const { data } = await api.post<ApiEnvelope<T>>(url, body)
    return data.data
  } catch (error) {
    throw toAuthError(error)
  }
}

export async function login(email: string, password: string): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/login', { email, password })
  if (!result?.token) {
    throw new AuthError(result?.message || 'Login failed.', 400)
  }
  const user: AuthUser = {
    id: result.id,
    userName: result.userName,
    email: result.email,
    role: result.role,
    token: result.token,
    expiresOn: result.expiresOn,
  }
  session.set(user)
  return user
}

export async function register(payload: RegisterRequest): Promise<RegisterResult> {
  return post<RegisterResult>('/api/auth/register', payload)
}

export async function sendOtp(email: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/send-otp', { email })
}

export async function verifyOtp(email: string, otp: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/verify-otp', { email, otp })
}

export async function forgotPassword(email: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/forget-password', { email })
}

export async function resetPassword(
  email: string,
  otpCode: string,
  newPassword: string,
): Promise<ResetResult> {
  return post<ResetResult>('/api/auth/reset-password', { email, otpCode, newPassword })
}

export async function addAdmin(payload: AddAdminRequest): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/add-admin', payload)
}

export async function logout() {
  try {
    await api.post('/api/auth/revoke-token')
  } catch {
    // the cookie may already be gone; clearing the local session is what matters
  }
  session.clear()
}

export function isLoggedIn() {
  return Boolean(session.get())
}
'@

Set-Content -Path 'src\api\maps.ts' -Encoding utf8 -Value @'
import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { MapListResponse, MapResponse } from '../types'

const KEY = ['maps'] as const

export const mapsQuery = {
  queryKey: KEY,
  queryFn: async () => {
    const { data } = await api.get<ApiEnvelope<MapListResponse>>('/api/map')
    return data.data.maps
  },
}

export const activeMapsQuery = {
  queryKey: ['maps', 'active'] as const,
  queryFn: async () => {
    const { data } = await api.get<ApiEnvelope<MapListResponse>>('/api/map/active')
    return data.data.maps
  },
}

export async function createMap(name: string, imageUrl: string) {
  const { data } = await api.post<ApiEnvelope<MapResponse>>('/api/map', { name, imageUrl })
  return data
}

export async function setMapStatus(id: number, isActive: boolean) {
  const { data } = await api.patch<ApiEnvelope<MapResponse>>(`/api/map/${id}/status`, { isActive })
  return data
}
'@

Set-Content -Path 'src\components\AuthShell.tsx' -Encoding utf8 -Value @'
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
      <div className="relative hidden flex-col overflow-hidden border border-line bg-surface/40 p-10 lg:flex cut-tl-br">
        <div
          className="pointer-events-none absolute inset-0 opacity-80"
          style={{
            background:
              'radial-gradient(80% 60% at 0% 100%, rgba(255,70,85,0.18), transparent 65%), linear-gradient(160deg, rgba(22,33,43,0.6), transparent 60%)',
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
          <div className="relative mt-auto space-y-3 pt-12 text-xs uppercase tracking-[0.2em] text-val-muted">
            {bullets.map((line) => (
              <div key={line} className="flex items-center gap-3">
                <span className="h-px w-8 shrink-0 bg-val-red" />
                {line}
              </div>
            ))}
          </div>
        ) : null}
      </div>

      <div className="border border-line-soft bg-ink-2 p-8 sm:p-10">{children}</div>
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
  return <p className="mt-1.5 text-[11px] leading-relaxed text-val-muted">{children}</p>
}

export function PasswordRules({ value }: { value: string }) {
  const rules = [
    { label: 'At least 6 characters', ok: value.length >= 6 },
    { label: 'Upper and lower case', ok: /[a-z]/.test(value) && /[A-Z]/.test(value) },
    { label: 'A number', ok: /\d/.test(value) },
    { label: 'A symbol', ok: /[^A-Za-z0-9]/.test(value) },
  ]
  if (!value) return null
  return (
    <ul className="mt-2 grid grid-cols-2 gap-1 text-[11px] text-val-muted">
      {rules.map((rule) => (
        <li key={rule.label} className={rule.ok ? 'text-emerald-300' : ''}>
          {rule.ok ? 'ok' : '--'} {rule.label}
        </li>
      ))}
    </ul>
  )
}
'@

Set-Content -Path 'src\components\GuestOnly.tsx' -Encoding utf8 -Value @'
import type { ReactNode } from 'react'
import { Navigate } from 'react-router-dom'
import { session } from '../lib/session'

/**
 * Auth pages (login, register, forgot password) are for signed out visitors only.
 * A signed in user who lands on one goes straight back into the site.
 */
export default function GuestOnly({ children }: { children: ReactNode }) {
  const user = session.get()
  if (user) return <Navigate to={user.role === 'Admin' ? '/admin/maps' : '/'} replace />
  return <>{children}</>
}
'@

Set-Content -Path 'src\components\Layout.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { logout } from '../api/auth'
import { session } from '../lib/session'
import { Button } from './ui'

const publicLinks = [
  { to: '/', label: 'Home', end: true },
  { to: '/tournaments', label: 'Tournaments', end: false },
]

const adminLinks = [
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
  const links = signedIn && user?.role === 'Admin' ? [...publicLinks, ...adminLinks] : publicLinks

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
'@

Set-Content -Path 'src\components\ProtectedRoute.tsx' -Encoding utf8 -Value @'
import type { ReactNode } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import { session } from '../lib/session'

export default function ProtectedRoute({
  children,
  adminOnly = false,
}: {
  children: ReactNode
  adminOnly?: boolean
}) {
  const location = useLocation()
  const user = session.get()

  if (!user) return <Navigate to="/login" replace state={{ from: location.pathname }} />

  if (adminOnly && user.role !== 'Admin') {
    return (
      <div className="mx-auto max-w-3xl px-5 py-24 text-center">
        <p className="label">403</p>
        <h1 className="mt-4 text-5xl">Admins only</h1>
        <p className="mt-4 text-sm text-val-muted">
          You are signed in as {user.userName}, and this page is for admins.
        </p>
        <p className="mt-6 text-sm">
          <Link to="/" className="text-val-red underline-offset-4 hover:underline">
            Back to the tournaments
          </Link>
        </p>
      </div>
    )
  }

  return <>{children}</>
}
'@

Set-Content -Path 'src\components\TournamentCard.tsx' -Encoding utf8 -Value @'
import { Link } from 'react-router-dom'
import type { TournamentCard as T } from '../lib/mock'
import { Chip } from './ui'

const toneFor = (status: T['status']) =>
  status === 'Running' ? 'live' : status === 'Registration' ? 'soon' : 'done'

const labelFor = (status: T['status']) =>
  status === 'Running' ? 'Live now' : status === 'Registration' ? 'Open' : status

export default function TournamentCard({ tournament }: { tournament: T }) {
  const { name, slug, status, teams, slots, startsAt, format, hue } = tournament
  const date = new Date(startsAt).toLocaleDateString('en-GB', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
  })
  const filled = slots ? Math.min(1, teams / slots) : 0
  const left = Math.max(0, slots - teams)

  return (
    <Link
      to={`/tournaments/${slug}`}
      className="group flex flex-col cut-tl-br border border-line bg-surface/50 transition-all duration-300 hover:-translate-y-1 hover:border-val-red/70 hover:bg-surface"
    >
      <div className="relative h-28 overflow-hidden">
        <div
          className="absolute inset-0 transition-transform duration-500 group-hover:scale-105"
          style={{
            background: `radial-gradient(120% 140% at 15% 10%, hsl(${hue} 70% 42% / 0.55), transparent 60%), linear-gradient(135deg, #16212b 0%, #0b131b 100%)`,
          }}
        />
        <div className="absolute inset-0 grid-lines opacity-60" />
        <div className="absolute inset-0 bg-gradient-to-t from-surface via-transparent to-transparent" />

        <div className="absolute left-4 top-4">
          <Chip tone={toneFor(status)}>{labelFor(status)}</Chip>
        </div>

        <div className="absolute bottom-2 right-4 font-display text-5xl leading-none text-val-white/10 tabular">
          {String(tournament.id).padStart(2, '0')}
        </div>
      </div>

      <div className="flex flex-1 flex-col px-5 pb-5 pt-2">
        <h3 className="text-2xl transition-colors group-hover:text-val-red">{name}</h3>
        <p className="mt-1 text-[11px] uppercase tracking-[0.18em] text-val-muted">{format}</p>

        <div className="mt-5 flex items-center justify-between text-[11px] uppercase tracking-[0.2em]">
          <span className="text-val-muted">Starts</span>
          <span className="tabular text-val-white/80">{date}</span>
        </div>

        <div className="mt-auto pt-5">
          <div className="flex items-end justify-between">
            <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Teams</p>
            <p className="font-display text-lg leading-none tabular">
              <span className={teams >= slots ? 'text-val-red' : 'text-val-white'}>{teams}</span>
              <span className="text-val-muted"> / {slots}</span>
            </p>
          </div>

          <div className="mt-2 h-[3px] w-full overflow-hidden bg-line-soft">
            <div
              className={`h-full transition-all duration-500 ${
                teams >= slots ? 'bg-val-red' : 'bg-val-red/70'
              }`}
              style={{ width: `${filled * 100}%` }}
            />
          </div>

          <p className="mt-2 text-[10px] uppercase tracking-[0.2em] text-val-muted">
            {status === 'Registration'
              ? left > 0
                ? `${left} ${left === 1 ? 'slot' : 'slots'} left`
                : 'Registration full'
              : status === 'Running'
                ? 'Bracket in progress'
                : status === 'Finished'
                  ? 'Final standings published'
                  : 'Draft, not announced'}
          </p>
        </div>
      </div>
    </Link>
  )
}
'@

Set-Content -Path 'src\components\ui.tsx' -Encoding utf8 -Value @'
import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'

type ButtonProps = {
  children: ReactNode
  to?: string
  onClick?: () => void
  variant?: 'primary' | 'ghost' | 'quiet'
  size?: 'sm' | 'md' | 'lg'
  type?: 'button' | 'submit'
  disabled?: boolean
  className?: string
}

const sizes = {
  sm: 'px-4 py-2 text-xs',
  md: 'px-6 py-3 text-sm',
  lg: 'px-8 py-4 text-base',
}

const variants = {
  primary:
    'bg-val-red text-ink-deep hover:bg-val-white hover:text-ink-deep shadow-[0_10px_30px_-12px_rgba(255,70,85,0.9)]',
  ghost:
    'border border-line text-val-white hover:border-val-red hover:text-val-red bg-transparent',
  quiet: 'text-val-muted hover:text-val-white bg-transparent',
}

export function Button({
  children,
  to,
  onClick,
  variant = 'primary',
  size = 'md',
  type = 'button',
  disabled,
  className = '',
}: ButtonProps) {
  const cls = [
    'cut-tr inline-flex items-center justify-center gap-2 font-display uppercase tracking-[0.16em] transition-all duration-200',
    sizes[size],
    variants[variant],
    disabled ? 'opacity-40 pointer-events-none' : '',
    className,
  ].join(' ')

  if (to) {
    return (
      <Link to={to} className={cls}>
        {children}
      </Link>
    )
  }

  return (
    <button type={type} onClick={onClick} disabled={disabled} className={cls}>
      {children}
    </button>
  )
}

export function Chip({
  children,
  tone = 'muted',
}: {
  children: ReactNode
  tone?: 'live' | 'soon' | 'done' | 'muted'
}) {
  const tones = {
    live: 'bg-val-red text-ink-deep',
    soon: 'bg-val-white text-ink-deep',
    done: 'bg-surface-2 text-val-muted',
    muted: 'bg-surface-2 text-val-muted',
  }
  return (
    <span
      className={`inline-flex items-center gap-1.5 px-2.5 py-1 font-display text-[10px] uppercase tracking-[0.2em] ${tones[tone]}`}
    >
      {tone === 'live' && <span className="h-1.5 w-1.5 rounded-full bg-ink-deep animate-pulse" />}
      {children}
    </span>
  )
}

export function SectionTitle({
  label,
  title,
  action,
}: {
  label?: string
  title: string
  action?: ReactNode
}) {
  return (
    <div className="flex items-end justify-between gap-6 border-b border-line-soft pb-4">
      <div>
        {label && <p className="label mb-2">{label}</p>}
        <h2 className="text-3xl md:text-4xl">{title}</h2>
      </div>
      {action}
    </div>
  )
}

export function Stat({ value, label }: { value: string; label: string }) {
  return (
    <div className="border-l border-line pl-4">
      <div className="font-display text-3xl tabular md:text-4xl">{value}</div>
      <div className="mt-1 text-[11px] uppercase tracking-[0.22em] text-val-muted">{label}</div>
    </div>
  )
}

export function Panel({ children, className = '' }: { children: ReactNode; className?: string }) {
  return (
    <div className={`cut-tl-br border border-line bg-surface/60 backdrop-blur-sm ${className}`}>
      {children}
    </div>
  )
}

export function Field({
  label,
  ...props
}: { label: string } & React.InputHTMLAttributes<HTMLInputElement>) {
  return (
    <label className="block">
      <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">{label}</span>
      <input
        {...props}
        className="mt-2 w-full border border-line bg-ink px-4 py-3 text-sm outline-none transition-all duration-200 placeholder:text-val-muted/60 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
      />
    </label>
  )
}

export function EmptyState({ title, hint }: { title: string; hint?: string }) {
  return (
    <div className="cut-tl-br border border-dashed border-line bg-surface/30 px-6 py-14 text-center">
      <p className="font-display text-xl uppercase tracking-wide text-val-white">{title}</p>
      {hint && <p className="mt-2 text-sm text-val-muted">{hint}</p>}
    </div>
  )
}
'@

Set-Content -Path 'src\index.css' -Encoding utf8 -Value @'
@import "tailwindcss";

@theme {
  --color-ink: #0f1923;
  --color-ink-2: #0b131b;
  --color-ink-deep: #070d12;
  --color-surface: #16212b;
  --color-surface-2: #1d2a35;
  --color-line: #2a3641;
  --color-line-soft: #1e2a34;
  --color-val-red: #ff4655;
  --color-val-red-dark: #b8303c;
  --color-val-white: #ece8e1;
  --color-val-muted: #8494a0;

  --font-display: "Anton", "Impact", sans-serif;
  --font-body: "Barlow", system-ui, sans-serif;

  --animate-rise: rise 0.6s cubic-bezier(0.16, 1, 0.3, 1) both;
}

@keyframes rise {
  from {
    opacity: 0;
    transform: translateY(14px);
  }
  to {
    opacity: 1;
    transform: translateY(0);
  }
}

@layer base {
  html {
    color-scheme: dark;
    scroll-behavior: smooth;
  }

  body {
    @apply bg-ink text-val-white font-body antialiased;
    background-image:
      radial-gradient(1200px 600px at 12% -10%, rgba(255, 70, 85, 0.1), transparent 60%),
      radial-gradient(900px 500px at 88% 0%, rgba(70, 120, 160, 0.08), transparent 55%);
    background-attachment: fixed;
  }

  h1,
  h2,
  h3 {
    @apply font-display uppercase;
    letter-spacing: 0.01em;
    line-height: 1;
  }

  ::selection {
    @apply bg-val-red text-ink-deep;
  }

  ::-webkit-scrollbar {
    width: 10px;
    height: 10px;
  }
  ::-webkit-scrollbar-track {
    background: #0b131b;
  }
  ::-webkit-scrollbar-thumb {
    background: #2a3641;
    border: 2px solid #0b131b;
  }
  ::-webkit-scrollbar-thumb:hover {
    background: var(--color-val-red);
  }
}

/* --- shapes --------------------------------------------------------------- */

@utility cut-tr-bl {
  clip-path: polygon(0 0, calc(100% - 18px) 0, 100% 18px, 100% 100%, 18px 100%, 0 calc(100% - 18px));
}

@utility cut-tr {
  clip-path: polygon(0 0, calc(100% - 10px) 0, 100% 10px, 100% 100%, 0 100%);
}

@utility cut-tl-br {
  clip-path: polygon(14px 0, 100% 0, 100% calc(100% - 14px), calc(100% - 14px) 100%, 0 100%, 0 14px);
}

/* --- textures ------------------------------------------------------------- */

@utility grid-lines {
  background-image:
    linear-gradient(to right, rgba(236, 232, 225, 0.045) 1px, transparent 1px),
    linear-gradient(to bottom, rgba(236, 232, 225, 0.045) 1px, transparent 1px);
  background-size: 56px 56px;
  mask-image: radial-gradient(120% 100% at 50% 0%, #000 35%, transparent 90%);
  -webkit-mask-image: radial-gradient(120% 100% at 50% 0%, #000 35%, transparent 90%);
}

@utility diagonal-lines {
  background-image: repeating-linear-gradient(
    -45deg,
    rgba(255, 70, 85, 0.14) 0 1px,
    transparent 1px 9px
  );
  mask-image: linear-gradient(to left, #000 30%, transparent 100%);
  -webkit-mask-image: linear-gradient(to left, #000 30%, transparent 100%);
}

@utility vignette {
  box-shadow: inset 0 0 120px 30px rgba(7, 13, 18, 0.9);
}

/* --- misc ----------------------------------------------------------------- */

@utility label {
  @apply font-display uppercase text-[11px] tracking-[0.28em] text-val-red;
}

@utility tabular {
  font-variant-numeric: tabular-nums;
}
'@

Set-Content -Path 'src\lib\api.ts' -Encoding utf8 -Value @'
import axios from 'axios'

export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5002'

export const api = axios.create({
  baseURL: API_URL,
  withCredentials: true,
})

const TOKEN_KEY = 'vt.token'
const USER_KEY = 'vt.user'

export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (token: string) => localStorage.setItem(TOKEN_KEY, token),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

export function clearSessionStorage() {
  localStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem(USER_KEY)
}

api.interceptors.request.use((config) => {
  const token = tokenStore.get()
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

type RetryableConfig = { _retry?: boolean } & Record<string, unknown>

api.interceptors.response.use(
  (response) => response,
  async (error) => {
    const original = error.config as RetryableConfig | undefined
    const url = String(original?.url ?? '')
    const isAuthCall = url.includes('/api/auth/')

    // One silent refresh with the HttpOnly cookie before giving up on the session.
    if (error.response?.status === 401 && original && !original._retry && !isAuthCall) {
      original._retry = true
      try {
        const { data } = await axios.post(
          `${API_URL}/api/auth/refresh-token`,
          {},
          { withCredentials: true },
        )
        const token = data?.data?.token as string | undefined
        if (token) {
          tokenStore.set(token)
          const headers = (original.headers ?? {}) as Record<string, string>
          original.headers = { ...headers, Authorization: `Bearer ${token}` }
          return api(original as never)
        }
      } catch {
        // fall through to the redirect below
      }
    }

    if (error.response?.status === 401) {
      clearSessionStorage()
      if (!window.location.pathname.startsWith('/login')) {
        window.location.href = '/login'
      }
    }

    return Promise.reject(error)
  },
)

export type ApiEnvelope<T> = {
  data: T
  message: string
  statusCode: number
  errors: string[]
  succeeded: boolean
}

export function errorMessage(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const payload = error.response?.data as { errors?: string[]; message?: string } | undefined
    if (payload?.errors?.length) return payload.errors.join(' / ')
    if (payload?.message) return payload.message
    if (error.code === 'ERR_NETWORK') return 'Cannot reach the API. Is it running?'
    return error.message
  }
  return 'Something went wrong.'
}
'@

Set-Content -Path 'src\lib\mock.ts' -Encoding utf8 -Value @'
// Placeholder content so the layout can be judged before the tournament API exists.
export type TournamentStatus = 'Draft' | 'Registration' | 'Running' | 'Finished'

export type TournamentCard = {
  id: number
  name: string
  slug: string
  status: TournamentStatus
  teams: number
  slots: number
  startsAt: string
  format: string
  hue: number
}

export const tournaments: TournamentCard[] = [
  {
    id: 1,
    name: 'Rift Open',
    slug: 'rift-open',
    status: 'Registration',
    teams: 11,
    slots: 16,
    startsAt: '2026-12-18',
    format: 'R16 BO1 / SF BO3 / Final BO5',
    hue: 352,
  },
  {
    id: 2,
    name: 'Ascent Clash',
    slug: 'ascent-clash',
    status: 'Running',
    teams: 8,
    slots: 8,
    startsAt: '2026-12-09',
    format: 'QF BO1 / SF BO3 / Final BO3',
    hue: 196,
  },
  {
    id: 3,
    name: 'Haven Cup',
    slug: 'haven-cup',
    status: 'Draft',
    teams: 0,
    slots: 16,
    startsAt: '2027-01-08',
    format: 'R16 BO1 / Final BO5',
    hue: 32,
  },
  {
    id: 4,
    name: 'Bind Invitational',
    slug: 'bind-invitational',
    status: 'Finished',
    teams: 8,
    slots: 8,
    startsAt: '2026-11-22',
    format: 'QF BO1 / Final BO3',
    hue: 268,
  },
]

export const standings = [
  { team: 'Nile Vipers', tag: 'NVL', w: 4, l: 1, mapDiff: '+6' },
  { team: 'Cairo Syndicate', tag: 'CSY', w: 3, l: 2, mapDiff: '+3' },
  { team: 'Delta Five', tag: 'DLT', w: 3, l: 2, mapDiff: '+1' },
  { team: 'Zagazig Wolves', tag: 'ZGW', w: 2, l: 3, mapDiff: '-2' },
  { team: 'Red Sea', tag: 'RDS', w: 2, l: 3, mapDiff: '-3' },
  { team: 'Pharaohs', tag: 'PHR', w: 1, l: 4, mapDiff: '-5' },
]

export const bracket = [
  {
    round: 'Quarterfinals',
    bestOf: 1,
    matches: [
      { a: 'Nile Vipers', b: 'Pharaohs', scoreA: 13, scoreB: 7, done: true },
      { a: 'Cairo Syndicate', b: 'Red Sea', scoreA: 13, scoreB: 10, done: true },
      { a: 'Delta Five', b: 'Zagazig Wolves', scoreA: 9, scoreB: 13, done: true },
      { a: 'TBD', b: 'TBD', scoreA: null, scoreB: null, done: false },
    ],
  },
  {
    round: 'Semifinals',
    bestOf: 3,
    matches: [
      { a: 'Nile Vipers', b: 'Cairo Syndicate', scoreA: null, scoreB: null, done: false },
      { a: 'Zagazig Wolves', b: 'TBD', scoreA: null, scoreB: null, done: false },
    ],
  },
  {
    round: 'Final',
    bestOf: 5,
    matches: [{ a: 'TBD', b: 'TBD', scoreA: null, scoreB: null, done: false }],
  },
]

export const mapPool = [
  { name: 'Ascent', picked: 6 },
  { name: 'Bind', picked: 4 },
  { name: 'Haven', picked: 5 },
  { name: 'Split', picked: 3 },
  { name: 'Lotus', picked: 2 },
  { name: 'Sunset', picked: 1 },
  { name: 'Icebox', picked: 0 },
]

export const rosters: Record<string, string[]> = {
  NVL: ['vipers#eg1', 'khaled#4040', 'zezo#ace', 'nour#fps', 'tarek#0001'],
  CSY: ['syn#cairo', 'omar#777', 'youssef#ok', 'hazem#x', 'mina#v'],
  DLT: ['delta#one', 'sherif#55', 'adel#gg', 'bassel#22', 'kareem#9'],
  ZGW: ['wolf#zg', 'amr#1313', 'hany#z', 'saeed#77', 'fady#q'],
  RDS: ['redsea#r', 'mostafa#1', 'ihab#2', 'gamal#3', 'ziad#4'],
  PHR: ['pharaoh#p', 'anas#5', 'tamer#6', 'wael#7', 'sherif#8'],
}
'@

Set-Content -Path 'src\lib\session.ts' -Encoding utf8 -Value @'
import type { AuthUser } from '../types'
import { tokenStore } from './api'

const USER_KEY = 'vt.user'

function read(): AuthUser | null {
  const raw = localStorage.getItem(USER_KEY)
  if (!raw) return null
  try {
    const parsed = JSON.parse(raw) as AuthUser
    return parsed?.token ? parsed : null
  } catch {
    return null
  }
}

export const session = {
  get(): AuthUser | null {
    const user = read()
    if (!user) return null
    if (new Date(user.expiresOn).getTime() < Date.now()) {
      session.clear()
      return null
    }
    return user
  },
  set(user: AuthUser) {
    localStorage.setItem(USER_KEY, JSON.stringify(user))
    tokenStore.set(user.token)
  },
  clear() {
    localStorage.removeItem(USER_KEY)
    tokenStore.clear()
  },
  isAdmin(): boolean {
    return session.get()?.role === 'Admin'
  },
}
'@

Set-Content -Path 'src\main.tsx' -Encoding utf8 -Value @'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import App from './App'
import './index.css'

const queryClient = new QueryClient({
  defaultOptions: {
    queries: { retry: 1, refetchOnWindowFocus: false },
  },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <App />
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
)
'@

Set-Content -Path 'src\pages\ForgotPasswordPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AuthError, forgotPassword } from '../api/auth'
import AuthShell, { Alert } from '../components/AuthShell'
import { Button, Field } from '../components/ui'

export default function ForgotPasswordPage() {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      await forgotPassword(email.trim())
      navigate('/reset-password', {
        state: { email: email.trim(), notice: 'If that email exists, a reset code is on its way.' },
      })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not send the code.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Recovery"
      title={
        <>
          Locked
          <br />
          <span className="text-val-red">out?</span>
        </>
      }
    >
      <h2 className="text-3xl">Send me a code</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          placeholder="you@example.com"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy} className="w-full">
          {busy ? 'Sending...' : 'Send reset code'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        Remembered it?{' '}
        <Link to="/login" className="text-val-red underline-offset-4 hover:underline">
          Back to sign in
        </Link>
      </p>
    </AuthShell>
  )
}
'@

Set-Content -Path 'src\pages\HomePage.tsx' -Encoding utf8 -Value @'
import { Link } from 'react-router-dom'
import TournamentCard from '../components/TournamentCard'
import { Button, Chip, SectionTitle, Stat } from '../components/ui'
import { session } from '../lib/session'
import { tournaments } from '../lib/mock'

const steps = [
  {
    n: '01',
    title: 'Register',
    body: 'Sign in with Discord, lock a Riot ID, and build your five before registration closes.',
  },
  {
    n: '02',
    title: 'Draft & veto',
    body: 'The bracket is drawn at random. Captains veto maps live, seven in the pool, no timers.',
  },
  {
    n: '03',
    title: 'Play & climb',
    body: 'Upload the scoreboard in the match room, the admin confirms, and the bracket moves.',
  },
]

export default function HomePage() {
  const signedIn = Boolean(session.get())
  const featured = tournaments.find((t) => t.status === 'Running') ?? tournaments[0]
  const open = tournaments.filter((t) => t.status === 'Registration')
  const shortlist = [
    ...open,
    ...tournaments.filter((t) => t.status === 'Running'),
    ...tournaments.filter((t) => t.status === 'Draft'),
    ...tournaments.filter((t) => t.status === 'Finished'),
  ].slice(0, 3)

  return (
    <div>
      {/* hero */}
      <section className="relative overflow-hidden border-b border-line-soft">
        <div className="absolute inset-0 grid-lines opacity-70" />
        <div className="absolute inset-0 vignette" />
        <div
          className="absolute -right-24 top-0 h-full w-[46%] diagonal-lines opacity-40"
          aria-hidden
        />
        <div
          className="absolute -left-40 bottom-[-30%] h-[70%] w-[60%] rotate-[-12deg] bg-gradient-to-r from-val-red/20 to-transparent blur-2xl"
          aria-hidden
        />

        <div className="relative mx-auto max-w-6xl px-5 py-20 md:py-28">
          <div className="grid items-end gap-12 lg:grid-cols-[1.15fr_0.85fr]">
            <div className="animate-rise">
              <div className="flex items-center gap-3">
                <span className="h-px w-10 bg-val-red" />
                <p className="label">Season 01 / Egypt</p>
              </div>

              <h1 className="mt-7 text-6xl leading-[0.96] tracking-[0.01em] sm:text-7xl md:text-8xl">
                Five players.
                <br />
                One bracket.
                <br />
                <span className="text-val-red">No excuses.</span>
              </h1>

              <p className="mt-8 max-w-lg text-base leading-relaxed text-val-muted">
                Community-run Valorant 5v5 tournaments. Random draws, live map veto, results
                confirmed by the admin, and every standing public.
              </p>

              <div className="mt-9 flex flex-wrap items-center gap-3">
                <Button to="/tournaments" size="lg">
                  Browse tournaments
                </Button>
                {signedIn ? (
                  <Button to="/tournaments" size="lg" variant="ghost">
                    Register a team
                  </Button>
                ) : (
                  <Button to="/register" size="lg" variant="ghost">
                    Create an account
                  </Button>
                )}
              </div>
            </div>

            {/* featured panel */}
            <div className="animate-rise [animation-delay:120ms]">
              <div className="cut-tl-br border border-line bg-surface/70 p-6 backdrop-blur">
                <div className="flex items-center justify-between">
                  <p className="label">Live now</p>
                  <Chip tone="live">In progress</Chip>
                </div>

                <h2 className="mt-4 text-3xl">{featured.name}</h2>
                <p className="mt-1 text-xs uppercase tracking-[0.18em] text-val-muted">
                  {featured.format}
                </p>

                <div className="mt-6 flex items-center justify-between border-t border-line-soft pt-5">
                  <div>
                    <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Teams</p>
                    <p className="font-display text-2xl tabular">
                      {featured.teams}
                      <span className="text-val-muted"> / {featured.slots}</span>
                    </p>
                  </div>
                  <div>
                    <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Round</p>
                    <p className="font-display text-2xl">Semifinals</p>
                  </div>
                </div>

                <Button to={`/tournaments/${featured.slug}`} className="mt-6 w-full" size="sm">
                  Open tournament
                </Button>
              </div>
            </div>
          </div>

          <div className="mt-16 grid grid-cols-2 gap-6 border-t border-line-soft pt-8 sm:grid-cols-4">
            <Stat value="4" label="Tournaments" />
            <Stat value="27" label="Teams" />
            <Stat value="118" label="Matches" />
            <Stat value="7" label="Maps in pool" />
          </div>
        </div>
      </section>

      {/* open tournaments */}
      <section className="mx-auto max-w-6xl px-5 py-16">
        <SectionTitle
          label="Season 01"
          title="Get your five in"
          action={
            <Link
              to="/tournaments"
              className="font-display text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
            >
              All tournaments
              <span className="ml-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-t border-r border-current" aria-hidden />
            </Link>
          }
        />

        <div className="mt-8 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {shortlist.map((t) => (
            <TournamentCard key={t.id} tournament={t} />
          ))}
        </div>
      </section>

      {/* how it works */}
      <section className="border-y border-line-soft bg-ink-2">
        <div className="mx-auto max-w-6xl px-5 py-16">
          <SectionTitle label="How it runs" title="Three steps, no drama" />

          <div className="mt-10 grid gap-8 md:grid-cols-3">
            {steps.map((s) => (
              <div key={s.n} className="relative border-l border-line pl-6">
                <span className="font-display text-5xl leading-none text-val-red/30">{s.n}</span>
                <h3 className="mt-3 text-xl">{s.title}</h3>
                <p className="mt-2 text-sm leading-relaxed text-val-muted">{s.body}</p>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* closing */}
      <section className="mx-auto max-w-6xl px-5 py-20">
        <div className="cut-tl-br relative overflow-hidden border border-line bg-surface/40 px-8 py-14 text-center">
          <div className="absolute inset-0 diagonal-lines opacity-20" aria-hidden />
          <div className="relative">
            <h2 className="text-4xl md:text-5xl">
              Ready to <span className="text-val-red">queue up?</span>
            </h2>
            <p className="mx-auto mt-4 max-w-md text-sm text-val-muted">
              Registration takes two minutes. You only need five players and a Discord.
            </p>
            <div className="mt-8 flex justify-center">
              <Button to="/tournaments" size="lg">
                Find a tournament
              </Button>
            </div>
          </div>
        </div>
      </section>
    </div>
  )
}
'@

Set-Content -Path 'src\pages\LoginPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, login } from '../api/auth'
import AuthShell, { Alert } from '../components/AuthShell'
import { Button, Field } from '../components/ui'

export default function LoginPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const prefill = (location.state as { email?: string; notice?: string } | null) ?? null

  const [email, setEmail] = useState(prefill?.email ?? '')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [notice] = useState(prefill?.notice ?? '')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      const user = await login(email.trim(), password)
      navigate(user.role === 'Admin' ? '/admin/maps' : '/', { replace: true })
    } catch (err) {
      if (err instanceof AuthError && err.status === 403) {
        navigate('/verify-email', { state: { email: email.trim(), notice: err.message } })
        return
      }
      setError(err instanceof Error ? err.message : 'Login failed.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Sign in"
      title={
        <>
          Back to the
          <br />
          <span className="text-val-red">bracket.</span>
        </>
      }
    >
      <h2 className="text-3xl">Welcome back</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        {notice && <Alert tone="success">{notice}</Alert>}

        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          placeholder="you@example.com"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        <div>
          <Field
            label="Password"
            type="password"
            required
            autoComplete="current-password"
            placeholder="Your password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
          <div className="mt-2 text-right">
            <Link
              to="/forgot-password"
              className="text-[11px] uppercase tracking-[0.18em] text-val-muted transition-colors hover:text-val-red"
            >
              Forgot password?
            </Link>
          </div>
        </div>

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy} className="w-full">
          {busy ? 'Signing in...' : 'Sign in'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        No account yet?{' '}
        <Link to="/register" className="text-val-red underline-offset-4 hover:underline">
          Create an account
        </Link>
      </p>
    </AuthShell>
  )
}
'@

Set-Content -Path 'src\pages\RegisterPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AuthError, register } from '../api/auth'
import AuthShell, { Alert, FieldHint, PasswordRules } from '../components/AuthShell'
import { Button, Field } from '../components/ui'

const riotPattern = /^[^#\s]{3,}#[A-Za-z0-9]{3,}$/

export default function RegisterPage() {
  const navigate = useNavigate()
  const [form, setForm] = useState({
    userName: '',
    discordId: '',
    riotId: '',
    email: '',
    password: '',
    confirm: '',
  })
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm((prev) => ({ ...prev, [key]: e.target.value }))

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')

    if (!riotPattern.test(form.riotId.trim())) {
      setError('Riot ID must look like Name#1234 (the tag needs at least 3 characters).')
      return
    }
    if (form.password !== form.confirm) {
      setError('The two passwords do not match.')
      return
    }

    setBusy(true)
    try {
      await register({
        userName: form.userName.trim(),
        discordId: form.discordId.trim(),
        riotId: form.riotId.trim(),
        email: form.email.trim(),
        password: form.password,
      })
      navigate('/verify-email', {
        state: { email: form.email.trim(), notice: 'Account created. Check your email for the 6 digit code.' },
      })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Registration failed.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Player account"
      title={
        <>
          Create your
          <br />
          <span className="text-val-red">account.</span>
        </>
      }
    >
      <h2 className="text-3xl">Register</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        <Field
          label="Username"
          required
          maxLength={50}
          autoComplete="username"
          placeholder="how the site knows you"
          value={form.userName}
          onChange={set('userName')}
        />

        <div className="grid gap-5 sm:grid-cols-2">
          <Field
            label="Discord ID"
            required
            maxLength={50}
            placeholder="yourname"
            value={form.discordId}
            onChange={set('discordId')}
          />
          <div>
            <Field
              label="Riot ID"
              required
              maxLength={50}
              placeholder="Player#1234"
              value={form.riotId}
              onChange={set('riotId')}
            />
            <FieldHint>Exactly as it shows in game, including the #tag.</FieldHint>
          </div>
        </div>

        <Field
          label="Email"
          type="email"
          required
          maxLength={50}
          autoComplete="email"
          placeholder="you@example.com"
          value={form.email}
          onChange={set('email')}
        />

        <div>
          <Field
            label="Password"
            type="password"
            required
            autoComplete="new-password"
            placeholder="At least 6 characters"
            value={form.password}
            onChange={set('password')}
          />
          <PasswordRules value={form.password} />
        </div>

        <Field
          label="Confirm password"
          type="password"
          required
          autoComplete="new-password"
          placeholder="Type it again"
          value={form.confirm}
          onChange={set('confirm')}
        />

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy} className="w-full">
          {busy ? 'Creating account...' : 'Create account'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        Already registered?{' '}
        <Link to="/login" className="text-val-red underline-offset-4 hover:underline">
          Sign in
        </Link>
      </p>
    </AuthShell>
  )
}
'@

Set-Content -Path 'src\pages\ResetPasswordPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, resetPassword } from '../api/auth'
import AuthShell, { Alert, PasswordRules } from '../components/AuthShell'
import { Button, Field } from '../components/ui'

export default function ResetPasswordPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const state = (location.state as { email?: string; notice?: string } | null) ?? null

  const [email, setEmail] = useState(state?.email ?? '')
  const [code, setCode] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    if (password !== confirm) {
      setError('The two passwords do not match.')
      return
    }
    setBusy(true)
    try {
      await resetPassword(email.trim(), code.trim(), password)
      navigate('/login', { state: { email: email.trim(), notice: 'Password changed. Sign in with the new one.' } })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not reset the password.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      eyebrow="Recovery"
      title={
        <>
          New password,
          <br />
          <span className="text-val-red">same account.</span>
        </>
      }
    >
      <h2 className="text-3xl">Set a new one</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        {state?.notice && <Alert tone="success">{state.notice}</Alert>}

        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        <label className="block">
          <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">6 digit code</span>
          <input
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            required
            placeholder="000000"
            value={code}
            onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
            className="mt-2 w-full border border-line bg-ink px-4 py-3 text-center font-display text-2xl tracking-[0.5em] outline-none transition-all duration-200 placeholder:text-val-muted/40 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
          />
        </label>

        <div>
          <Field
            label="New password"
            type="password"
            required
            autoComplete="new-password"
            placeholder="At least 6 characters"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
          <PasswordRules value={password} />
        </div>

        <Field
          label="Confirm new password"
          type="password"
          required
          autoComplete="new-password"
          placeholder="Type it again"
          value={confirm}
          onChange={(e) => setConfirm(e.target.value)}
        />

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy || code.length !== 6} className="w-full">
          {busy ? 'Saving...' : 'Change password'}
        </Button>
      </form>

      <p className="mt-6 text-xs text-val-muted">
        <Link to="/login" className="text-val-red underline-offset-4 hover:underline">
          Back to sign in
        </Link>
      </p>
    </AuthShell>
  )
}
'@

Set-Content -Path 'src\pages\TournamentDetailPage.tsx' -Encoding utf8 -Value @'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { Button, Chip, Panel, SectionTitle } from '../components/ui'
import { bracket, mapPool, rosters, standings, tournaments } from '../lib/mock'

const tabs = ['Overview', 'Teams', 'Bracket'] as const

type Tab = (typeof tabs)[number]

const slugifyTab = (t: Tab) => t.toLowerCase()

function MatchRow({
  a,
  b,
  scoreA,
  scoreB,
  done,
}: {
  a: string
  b: string
  scoreA: number | null
  scoreB: number | null
  done: boolean
}) {
  const aWon = done && (scoreA ?? 0) > (scoreB ?? 0)
  const bWon = done && (scoreB ?? 0) > (scoreA ?? 0)

  return (
    <div className="border border-line-soft bg-surface/40">
      {[
        { name: a, score: scoreA, won: aWon },
        { name: b, score: scoreB, won: bWon },
      ].map((side, i) => (
        <div
          key={i}
          className={[
            'flex items-center justify-between px-3 py-2 text-sm',
            i === 0 ? 'border-b border-line-soft' : '',
            side.won ? 'text-val-white' : 'text-val-muted',
          ].join(' ')}
        >
          <span className={side.won ? 'font-semibold' : ''}>{side.name}</span>
          <span className={`font-display tabular ${side.won ? 'text-val-red' : ''}`}>
            {side.score ?? '-'}
          </span>
        </div>
      ))}
    </div>
  )
}

export default function TournamentDetailPage() {
  const { slug } = useParams()
  const tournament = tournaments.find((t) => t.slug === slug)
  const [params, setParams] = useSearchParams()
  const raw = params.get('tab')
  const tab: Tab = tabs.find((t) => slugifyTab(t) === raw) ?? 'Overview'
  const setTab = (t: Tab) =>
    setParams(t === 'Overview' ? {} : { tab: slugifyTab(t) }, { replace: true })

  if (!tournament) {
    return (
      <div className="mx-auto max-w-6xl px-5 py-20">
        <h1 className="text-4xl">Tournament not found</h1>
        <p className="mt-3 text-val-muted">
          It may have been removed.{' '}
          <Link to="/tournaments" className="text-val-red underline-offset-4 hover:underline">
            Back to tournaments
          </Link>
        </p>
      </div>
    )
  }

  return (
    <div>
      <section className="relative overflow-hidden border-b border-line-soft">
        <div
          className="absolute inset-0"
          style={{
            background: `radial-gradient(90% 120% at 10% 0%, hsl(${tournament.hue} 70% 40% / 0.35), transparent 60%)`,
          }}
        />
        <div className="absolute inset-0 grid-lines opacity-50" />

        <div className="relative mx-auto max-w-6xl px-5 py-14">
          <Link
            to="/tournaments"
            className="text-xs uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red"
          >
            <span className="mr-2 inline-block h-2 w-2 -translate-y-px rotate-45 border-b border-l border-current" aria-hidden />
            All tournaments
          </Link>

          <div className="mt-6 flex flex-wrap items-center gap-3">
            <Chip tone={tournament.status === 'Running' ? 'live' : 'soon'}>
              {tournament.status === 'Running' ? 'Live' : tournament.status}
            </Chip>
            <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
              {tournament.format}
            </span>
          </div>

          <h1 className="mt-4 text-6xl md:text-7xl">{tournament.name}</h1>

          <div className="mt-8 flex flex-wrap items-end justify-between gap-6 border-t border-line-soft pt-6">
            <div className="flex gap-10">
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Teams</p>
                <p className="font-display text-2xl tabular">
                  {tournament.teams}
                  <span className="text-val-muted"> / {tournament.slots}</span>
                </p>
              </div>
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Starts</p>
                <p className="font-display text-2xl tabular">
                  {new Date(tournament.startsAt).toLocaleDateString('en-GB', {
                    day: '2-digit',
                    month: 'short',
                    year: 'numeric',
                  })}
                </p>
              </div>
              <div>
                <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Format</p>
                <p className="font-display text-2xl">Double elim</p>
              </div>
            </div>

            <Button to="/login" size="md">
              Register team
            </Button>
          </div>
        </div>
      </section>

      <div className="mx-auto max-w-6xl px-5 py-10">
        <div className="flex gap-2 border-b border-line-soft">
          {tabs.map((t) => (
            <button
              key={t}
              onClick={() => setTab(t)}
              className={[
                'relative -mb-px px-4 py-3 font-display text-sm uppercase tracking-[0.18em] transition-colors',
                tab === t ? 'text-val-white' : 'text-val-muted hover:text-val-white',
              ].join(' ')}
            >
              {t}
              {tab === t && <span className="absolute inset-x-0 bottom-0 h-0.5 bg-val-red" />}
            </button>
          ))}
        </div>

        <div className="mt-8">
          {tab === 'Overview' && (
            <div className="grid gap-6 lg:grid-cols-[1.4fr_1fr]">
              <div>
                <SectionTitle label="Standings" title="Group stage" />
                <div className="mt-4 overflow-hidden border border-line-soft">
                  <table className="w-full text-sm">
                    <thead>
                      <tr className="bg-surface/70 text-left text-[10px] uppercase tracking-[0.2em] text-val-muted">
                        <th className="px-4 py-3 font-normal">#</th>
                        <th className="px-4 py-3 font-normal">Team</th>
                        <th className="px-4 py-3 text-center font-normal">W</th>
                        <th className="px-4 py-3 text-center font-normal">L</th>
                        <th className="px-4 py-3 text-center font-normal">Map diff</th>
                      </tr>
                    </thead>
                    <tbody>
                      {standings.map((row, i) => (
                        <tr
                          key={row.tag}
                          className="border-t border-line-soft transition-colors hover:bg-surface/60"
                        >
                          <td className="px-4 py-3 font-display tabular text-val-muted">{i + 1}</td>
                          <td className="px-4 py-3">
                            <span className="font-semibold">{row.team}</span>
                            <span className="ml-2 text-xs uppercase tracking-widest text-val-muted">
                              {row.tag}
                            </span>
                          </td>
                          <td className="px-4 py-3 text-center tabular">{row.w}</td>
                          <td className="px-4 py-3 text-center tabular text-val-muted">{row.l}</td>
                          <td className="px-4 py-3 text-center tabular">{row.mapDiff}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>

              <div>
                <SectionTitle label="Rules" title="The short version" />
                <Panel className="mt-4 p-6">
                  <ul className="space-y-3 text-sm text-val-muted">
                    {[
                      'Five players per team, one team per player per tournament.',
                      'Veto starts only with exactly seven active maps.',
                      'No timers in veto. If a captain stalls, the admin moves it.',
                      'The admin enters the score from the uploaded screenshot.',
                      'Rosters lock when registration closes.',
                    ].map((rule) => (
                      <li key={rule} className="flex gap-3">
                        <span className="mt-2 h-1 w-1 shrink-0 bg-val-red" />
                        {rule}
                      </li>
                    ))}
                  </ul>
                </Panel>

                <div className="mt-12">
                  <SectionTitle label="Map pool" title="Seven active" />
                </div>
                <Panel className="mt-4 p-6">
                  <div className="flex flex-wrap gap-2">
                    {mapPool.map((m) => (
                      <span
                        key={m.name}
                        className="border border-line px-3 py-1.5 text-xs uppercase tracking-[0.14em] text-val-muted"
                      >
                        {m.name}
                        <span className="ml-2 tabular text-val-white/40">{m.picked}</span>
                      </span>
                    ))}
                  </div>
                  <p className="mt-4 text-xs leading-relaxed text-val-muted">
                    Veto needs exactly seven maps. The admin keeps the pool current before each
                    draw.
                  </p>
                </Panel>
              </div>
            </div>
          )}

          {tab === 'Teams' && (
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {standings.map((team) => (
                <Panel key={team.tag} className="p-5">
                  <div className="flex items-start justify-between">
                    <div>
                      <p className="font-display text-xl">{team.team}</p>
                      <p className="mt-1 text-xs uppercase tracking-[0.2em] text-val-muted">
                        {team.tag}
                      </p>
                    </div>
                    <span className="font-display text-2xl text-val-muted tabular">
                      {team.w}-{team.l}
                    </span>
                  </div>
                  <ul className="mt-4 space-y-1.5 border-t border-line-soft pt-3 text-xs text-val-white/55">
                    {(rosters[team.tag] ?? []).map((player, i) => (
                      <li key={player} className="flex items-center justify-between">
                        <span className={i === 0 ? 'text-val-white' : ''}>{player}</span>
                        {i === 0 && (
                          <span className="text-[9px] uppercase tracking-[0.2em] text-val-red">
                            Captain
                          </span>
                        )}
                      </li>
                    ))}
                  </ul>
                </Panel>
              ))}
            </div>
          )}

          {tab === 'Bracket' && (
            <div className="overflow-x-auto pb-4">
              <div className="flex min-w-[760px] gap-10">
                {bracket.map((round) => (
                  <div key={round.round} className="flex-1">
                    <div className="mb-4 flex items-baseline justify-between">
                      <p className="font-display text-sm uppercase tracking-[0.18em]">
                        {round.round}
                      </p>
                      <span className="text-[10px] uppercase tracking-[0.2em] text-val-muted">
                        BO{round.bestOf}
                      </span>
                    </div>

                    <div className="flex flex-1 flex-col justify-around gap-4">
                      {round.matches.map((m, i) => (
                        <MatchRow key={i} {...m} />
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  )
}
'@

Set-Content -Path 'src\pages\TournamentsPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import TournamentCard from '../components/TournamentCard'
import { EmptyState } from '../components/ui'
import { tournaments, type TournamentStatus } from '../lib/mock'

const filters: Array<{ key: 'all' | TournamentStatus; label: string }> = [
  { key: 'all', label: 'All' },
  { key: 'Registration', label: 'Open' },
  { key: 'Running', label: 'Live' },
  { key: 'Finished', label: 'Finished' },
]

export default function TournamentsPage() {
  const [filter, setFilter] = useState<'all' | TournamentStatus>('all')
  const list = filter === 'all' ? tournaments : tournaments.filter((t) => t.status === filter)

  return (
    <div className="mx-auto max-w-6xl px-5 py-14">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Tournaments</p>
      </div>
      <h1 className="mt-5 text-5xl md:text-6xl">Pick your bracket</h1>

      <div className="mt-8 flex flex-wrap gap-2 border-b border-line-soft pb-4">
        {filters.map((f) => {
          const active = filter === f.key
          return (
            <button
              key={f.key}
              onClick={() => setFilter(f.key)}
              className={[
                'cut-tr px-4 py-2 font-display text-xs uppercase tracking-[0.18em] transition-colors',
                active
                  ? 'bg-val-red text-ink-deep'
                  : 'border border-line text-val-muted hover:border-val-red hover:text-val-red',
              ].join(' ')}
            >
              {f.label}
            </button>
          )
        })}
      </div>

      <div className="mt-8">
        {list.length === 0 ? (
          <EmptyState
            title="Nothing here yet"
            hint="No tournament in this state right now. Check the other tabs."
          />
        ) : (
          <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {list.map((t) => (
              <TournamentCard key={t.id} tournament={t} />
            ))}
          </div>
        )}
      </div>
    </div>
  )
}
'@

Set-Content -Path 'src\pages\VerifyEmailPage.tsx' -Encoding utf8 -Value @'
import { useEffect, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AuthError, sendOtp, verifyOtp } from '../api/auth'
import AuthShell, { Alert } from '../components/AuthShell'
import { Button, Field } from '../components/ui'

export default function VerifyEmailPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const state = (location.state as { email?: string; notice?: string } | null) ?? null

  const [email, setEmail] = useState(state?.email ?? '')
  const [code, setCode] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState(state?.notice ?? '')
  const [busy, setBusy] = useState(false)
  const [cooldown, setCooldown] = useState(0)
  const timer = useRef<number | null>(null)

  useEffect(() => {
    if (cooldown <= 0) return
    timer.current = window.setTimeout(() => setCooldown((c) => c - 1), 1000)
    return () => {
      if (timer.current) window.clearTimeout(timer.current)
    }
  }, [cooldown])

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      await verifyOtp(email.trim(), code.trim())
      navigate('/login', { state: { email: email.trim(), notice: 'Email verified. You can sign in now.' } })
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Verification failed.')
    } finally {
      setBusy(false)
    }
  }

  async function onResend() {
    setError('')
    try {
      await sendOtp(email.trim())
      setNotice('A new code is on its way.')
      setCooldown(45)
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not resend the code.')
    }
  }

  return (
    <AuthShell
      eyebrow="Verify"
      title={
        <>
          Check your
          <br />
          <span className="text-val-red">inbox.</span>
        </>
      }
    >
      <h2 className="text-3xl">Enter the code</h2>

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        {notice && <Alert tone="success">{notice}</Alert>}

        <Field
          label="Email"
          type="email"
          required
          autoComplete="email"
          placeholder="you@example.com"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />

        <label className="block">
          <span className="text-[10px] uppercase tracking-[0.22em] text-val-muted">6 digit code</span>
          <input
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            required
            placeholder="000000"
            value={code}
            onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
            className="mt-2 w-full border border-line bg-ink px-4 py-3 text-center font-display text-2xl tracking-[0.5em] outline-none transition-all duration-200 placeholder:text-val-muted/40 focus:border-val-red focus:shadow-[inset_3px_0_0_0_var(--color-val-red)]"
          />
        </label>

        {error && <Alert>{error}</Alert>}

        <Button type="submit" size="lg" disabled={busy || code.length !== 6} className="w-full">
          {busy ? 'Checking...' : 'Verify email'}
        </Button>
      </form>

      <div className="mt-6 flex items-center justify-between text-xs text-val-muted">
        <button
          type="button"
          onClick={onResend}
          disabled={cooldown > 0 || !email}
          className="uppercase tracking-[0.18em] transition-colors hover:text-val-red disabled:opacity-40"
        >
          {cooldown > 0 ? `Resend in ${cooldown}s` : 'Resend code'}
        </button>
        <Link to="/login" className="uppercase tracking-[0.18em] hover:text-val-red">
          Back to sign in
        </Link>
      </div>
    </AuthShell>
  )
}
'@

Set-Content -Path 'src\pages\admin\AdminsPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { AuthError, addAdmin } from '../../api/auth'
import { Alert, FieldHint, PasswordRules } from '../../components/AuthShell'
import { Button, Field, SectionTitle } from '../../components/ui'

const riotPattern = /^[^#\s]{3,}#[A-Za-z0-9]{3,}$/

const empty = { userName: '', discordId: '', riotId: '', email: '', password: '' }

export default function AdminsPage() {
  const [form, setForm] = useState(empty)
  const [error, setError] = useState('')
  const [done, setDone] = useState('')
  const [busy, setBusy] = useState(false)

  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm((prev) => ({ ...prev, [key]: e.target.value }))

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setDone('')

    if (!riotPattern.test(form.riotId.trim())) {
      setError('Riot ID must look like Name#1234 (the tag needs at least 3 characters).')
      return
    }

    setBusy(true)
    try {
      const result = await addAdmin({
        userName: form.userName.trim(),
        discordId: form.discordId.trim(),
        riotId: form.riotId.trim(),
        email: form.email.trim(),
        password: form.password,
      })
      setDone(`${result.message} They get a verification email before they can sign in.`)
      setForm(empty)
    } catch (err) {
      setError(err instanceof AuthError || err instanceof Error ? err.message : 'Could not add the admin.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="mx-auto max-w-3xl px-5 py-14">
      <SectionTitle label="Admin" title="Add an admin" />

      <form onSubmit={onSubmit} className="mt-8 space-y-5">
        <Field
          label="Username"
          required
          maxLength={50}
          placeholder="how the site knows them"
          value={form.userName}
          onChange={set('userName')}
        />

        <div className="grid gap-5 sm:grid-cols-2">
          <Field
            label="Discord ID"
            required
            maxLength={50}
            placeholder="theirname"
            value={form.discordId}
            onChange={set('discordId')}
          />
          <div>
            <Field
              label="Riot ID"
              required
              maxLength={50}
              placeholder="Player#1234"
              value={form.riotId}
              onChange={set('riotId')}
            />
            <FieldHint>Exactly as it shows in game, including the #tag.</FieldHint>
          </div>
        </div>

        <Field
          label="Email"
          type="email"
          required
          maxLength={50}
          placeholder="them@example.com"
          value={form.email}
          onChange={set('email')}
        />

        <div>
          <Field
            label="Temporary password"
            type="password"
            required
            autoComplete="new-password"
            placeholder="They can change it later"
            value={form.password}
            onChange={set('password')}
          />
          <PasswordRules value={form.password} />
        </div>

        {error && <Alert>{error}</Alert>}
        {done && <Alert tone="success">{done}</Alert>}

        <Button type="submit" size="lg" disabled={busy}>
          {busy ? 'Adding...' : 'Add admin'}
        </Button>
      </form>
    </div>
  )
}
'@

Set-Content -Path 'src\pages\admin\MapsPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { createMap, mapsQuery, setMapStatus } from '../../api/maps'
import { errorMessage } from '../../lib/api'
import { Button, Field, Panel } from '../../components/ui'
import type { MapDTO } from '../../types'

function MapCard({ map }: { map: MapDTO }) {
  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: (isActive: boolean) => setMapStatus(map.id, isActive),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['maps'] }),
  })

  return (
    <div
      className={[
        'group cut-tl-br overflow-hidden border bg-surface/50 transition-all duration-300',
        map.isActive ? 'border-line hover:border-val-red/70' : 'border-line/60 opacity-45 hover:opacity-80',
      ].join(' ')}
    >
      <div className="relative aspect-[16/9] bg-ink-deep">
        <img
          src={map.imageUrl}
          alt={map.name}
          loading="lazy"
          className="h-full w-full object-cover transition-transform duration-500 group-hover:scale-105"
          onError={(e) => {
            e.currentTarget.style.visibility = 'hidden'
          }}
        />
        <div className="absolute inset-0 bg-gradient-to-t from-surface via-transparent to-transparent" />

        <span
          className={[
            'absolute left-3 top-3 px-2 py-1 font-display text-[10px] uppercase tracking-[0.2em]',
            map.isActive ? 'bg-val-red text-ink-deep' : 'bg-surface-2 text-val-muted',
          ].join(' ')}
        >
          {map.isActive ? 'Active' : 'Off'}
        </span>
      </div>

      <div className="flex items-center justify-between gap-3 px-4 py-3">
        <span className="font-display uppercase tracking-[0.08em]">{map.name}</span>
        <button
          onClick={() => mutation.mutate(!map.isActive)}
          disabled={mutation.isPending}
          className="font-display text-[10px] uppercase tracking-[0.2em] text-val-muted transition-colors hover:text-val-red disabled:opacity-40"
        >
          {map.isActive ? 'Turn off' : 'Turn on'}
        </button>
      </div>
    </div>
  )
}

export default function MapsPage() {
  const queryClient = useQueryClient()
  const { data, isLoading, isError, error } = useQuery(mapsQuery)

  const [name, setName] = useState('')
  const [imageUrl, setImageUrl] = useState('')
  const [formError, setFormError] = useState('')

  const createMutation = useMutation({
    mutationFn: () => createMap(name.trim(), imageUrl.trim()),
    onSuccess: (result) => {
      if (!result.data.isSuccess) {
        setFormError(result.data.message ?? 'Could not add the map.')
        return
      }
      setName('')
      setImageUrl('')
      setFormError('')
      queryClient.invalidateQueries({ queryKey: ['maps'] })
    },
    onError: (err) => setFormError(errorMessage(err)),
  })

  const activeCount = data?.filter((m) => m.isActive).length ?? 0
  const ready = activeCount === 7

  return (
    <div className="mx-auto max-w-6xl px-5 py-12">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Admin</p>
      </div>

      <div className="mt-5 flex flex-wrap items-end justify-between gap-6">
        <h1 className="text-5xl">Map pool</h1>

        <div className="cut-tl-br border border-line bg-surface/50 px-5 py-3">
          <p className="text-[10px] uppercase tracking-[0.2em] text-val-muted">Veto pool</p>
          <p className="mt-1 font-display text-2xl tabular">
            <span className={ready ? 'text-val-red' : 'text-val-white'}>{activeCount}</span>
            <span className="text-val-muted"> / 7</span>
            <span className="ml-3 text-xs uppercase tracking-[0.2em] text-val-muted">
              {ready ? 'Ready' : 'Not ready'}
            </span>
          </p>
        </div>
      </div>

      <Panel className="mt-8 p-5">
        <form
          onSubmit={(e) => {
            e.preventDefault()
            setFormError('')
            createMutation.mutate()
          }}
          className="flex flex-wrap items-end gap-4"
        >
          <div className="min-w-44 flex-1">
            <Field
              label="Name"
              required
              maxLength={60}
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="Ascent"
            />
          </div>

          <div className="min-w-64 flex-[2]">
            <Field
              label="Image URL"
              required
              maxLength={300}
              value={imageUrl}
              onChange={(e) => setImageUrl(e.target.value)}
              placeholder="https://media.valorant-api.com/maps/.../splash.png"
            />
          </div>

          <Button type="submit" disabled={createMutation.isPending}>
            {createMutation.isPending ? 'Adding...' : 'Add map'}
          </Button>

          {formError && (
            <p className="w-full border-l-2 border-val-red bg-val-red/10 px-3 py-2 text-sm text-val-red">
              {formError}
            </p>
          )}
        </form>
      </Panel>

      <div className="mt-8">
        {isLoading && <p className="text-val-muted">Loading maps...</p>}
        {isError && (
          <p className="border-l-2 border-val-red bg-val-red/10 px-3 py-2 text-sm text-val-red">
            {errorMessage(error)}
          </p>
        )}

        {data && data.length === 0 && (
          <Panel className="px-6 py-14 text-center">
            <p className="font-display text-xl uppercase tracking-wide">No maps yet</p>
            <p className="mt-2 text-sm text-val-muted">
              Add the seven you want in the pool. Nothing here is ever deleted, only turned off.
            </p>
          </Panel>
        )}

        <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {data?.map((map) => (
            <MapCard key={map.id} map={map} />
          ))}
        </div>
      </div>
    </div>
  )
}
'@

Set-Content -Path 'src\types.ts' -Encoding utf8 -Value @'
export type MapDTO = {
  id: number
  name: string
  imageUrl: string
  isActive: boolean
}

export type MapListResponse = {
  isSuccess: boolean
  message: string | null
  maps: MapDTO[]
}

export type MapResponse = {
  isSuccess: boolean
  message: string | null
  map: MapDTO | null
}

export type LoginResponse = {
  id: string
  userName: string
  message: string
  isAuthenticated: boolean
  isVerified: boolean
  email: string
  role: string
  token: string
  expiresOn: string
}

export type AuthUser = {
  id: string
  userName: string
  email: string
  role: string
  token: string
  expiresOn: string
}

export type RegisterRequest = {
  userName: string
  discordId: string
  riotId: string
  email: string
  password: string
}

export type RegisterResult = {
  message: string
  email: string
  role: string
}

export type AddAdminRequest = RegisterRequest

export type OtpResult = {
  message: string
  isVerified?: boolean
  isSuccess?: boolean
}

export type ResetResult = {
  message: string
  isAuthenticated: boolean
}
'@

Set-Content -Path 'tsconfig.app.json' -Encoding utf8 -Value @'
{
  "compilerOptions": {
    "tsBuildInfoFile": "./node_modules/.tmp/tsconfig.app.tsbuildinfo",
    "target": "es2023",
    "lib": ["ES2023", "DOM"],
    "module": "esnext",
    "types": ["vite/client"],
    "allowArbitraryExtensions": true,
    "skipLibCheck": true,

    /* Bundler mode */
    "moduleResolution": "bundler",
    "allowImportingTsExtensions": true,
    "verbatimModuleSyntax": true,
    "moduleDetection": "force",
    "noEmit": true,
    "jsx": "react-jsx",

    /* Linting */
    "noUnusedLocals": true,
    "noUnusedParameters": true,
    "erasableSyntaxOnly": true,
    "noFallthroughCasesInSwitch": true
  },
  "include": ["src"]
}
'@

Set-Content -Path 'tsconfig.json' -Encoding utf8 -Value @'
{
  "files": [],
  "references": [
    { "path": "./tsconfig.app.json" },
    { "path": "./tsconfig.node.json" }
  ]
}
'@

Set-Content -Path 'tsconfig.node.json' -Encoding utf8 -Value @'
{
  "compilerOptions": {
    "tsBuildInfoFile": "./node_modules/.tmp/tsconfig.node.tsbuildinfo",
    "target": "es2023",
    "lib": ["ES2023"],
    "types": ["node"],
    "skipLibCheck": true,

    /* Bundler mode */
    "module": "nodenext",
    "allowImportingTsExtensions": true,
    "verbatimModuleSyntax": true,
    "moduleDetection": "force",
    "noEmit": true,

    /* Linting */
    "noUnusedLocals": true,
    "noUnusedParameters": true,
    "erasableSyntaxOnly": true,
    "noFallthroughCasesInSwitch": true
  },
  "include": ["vite.config.ts"]
}
'@

Set-Content -Path 'vite.config.ts' -Encoding utf8 -Value @'
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    strictPort: true,
  },
})
'@

Write-Host ""
Write-Host "Files written. Installing packages..." -ForegroundColor Cyan
npm install
Write-Host ""
Write-Host "Done. Next:" -ForegroundColor Green
Write-Host "  1. cd client"
Write-Host "  2. npm run dev                        (frontend: http://localhost:5173)"
Write-Host "  3. dotnet run --launch-profile http   (API: http://localhost:5002)"
