# ===========================================================================
# Valorant 5v5 - frontend setup (Windows PowerShell)
# Save this as setup-frontend.ps1 in the REPO ROOT (next to the .sln) and run:
#     powershell -ExecutionPolicy Bypass -File setup-frontend.ps1
# It creates client/, writes every file, then installs the packages.
# No prompts: it does not use `npm create vite`, it writes the project itself.
# ===========================================================================

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path "client/src/lib","client/src/api","client/src/components","client/src/pages/admin" | Out-Null
Set-Location client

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

Set-Content -Path 'tsconfig.json' -Encoding utf8 -Value @'
{
  "files": [],
  "references": [
    { "path": "./tsconfig.app.json" },
    { "path": "./tsconfig.node.json" }
  ]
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

Set-Content -Path 'index.html' -Encoding utf8 -Value @'
<!doctype html>
<html lang="en">
  <head>
    <meta charset="UTF-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>Valorant 5v5 — Tournaments</title>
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

Set-Content -Path 'src/index.css' -Encoding utf8 -Value @'
@import "tailwindcss";

@theme {
  --color-ink: #0f1923;
  --color-ink-deep: #080808;
  --color-surface: #1a242e;
  --color-surface-2: #222f3a;
  --color-line: #2a3641;
  --color-val-red: #ff4655;
  --color-val-white: #ece8e1;
  --color-val-muted: #7f8c96;

  --font-display: "Anton", "Impact", sans-serif;
  --font-body: "Barlow", system-ui, sans-serif;
}

@layer base {
  html {
    color-scheme: dark;
  }

  body {
    @apply bg-ink text-val-white font-body antialiased;
    background-image:
      radial-gradient(circle at 15% 0%, rgba(255, 70, 85, 0.08), transparent 45%),
      radial-gradient(circle at 85% 10%, rgba(255, 70, 85, 0.05), transparent 40%);
    background-attachment: fixed;
  }

  h1,
  h2,
  h3 {
    @apply font-display uppercase tracking-wide;
  }
}

@utility chamfer {
  clip-path: polygon(0 0, calc(100% - 14px) 0, 100% 14px, 100% 100%, 14px 100%, 0 calc(100% - 14px));
}

@utility chamfer-sm {
  clip-path: polygon(0 0, calc(100% - 8px) 0, 100% 8px, 100% 100%, 8px 100%, 0 calc(100% - 8px));
}
'@

Set-Content -Path 'src/main.tsx' -Encoding utf8 -Value @'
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

Set-Content -Path 'src/App.tsx' -Encoding utf8 -Value @'
import { Navigate, Route, Routes } from 'react-router-dom'
import Layout from './components/Layout'
import HomePage from './pages/HomePage'
import LoginPage from './pages/LoginPage'
import MapsPage from './pages/admin/MapsPage'
import { tokenStore } from './lib/api'

function RequireAuth({ children }: { children: React.ReactNode }) {
  if (!tokenStore.get()) return <Navigate to="/login" replace />
  return <>{children}</>
}

export default function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="login" element={<LoginPage />} />
        <Route
          path="admin/maps"
          element={
            <RequireAuth>
              <MapsPage />
            </RequireAuth>
          }
        />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  )
}
'@

Set-Content -Path 'src/lib/api.ts' -Encoding utf8 -Value @'
import axios from 'axios'

export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5002'

export const api = axios.create({
  baseURL: API_URL,
  withCredentials: true,
})

const TOKEN_KEY = 'vt.token'

export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (token: string) => localStorage.setItem(TOKEN_KEY, token),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

api.interceptors.request.use((config) => {
  const token = tokenStore.get()
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

api.interceptors.response.use(
  (response) => response,
  (error) => {
    if (error.response?.status === 401) {
      tokenStore.clear()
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
    if (payload?.errors?.length) return payload.errors.join(' · ')
    if (payload?.message) return payload.message
    if (error.code === 'ERR_NETWORK') return 'Cannot reach the API. Is it running?'
    return error.message
  }
  return 'Something went wrong.'
}
'@

Set-Content -Path 'src/types.ts' -Encoding utf8 -Value @'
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
'@

Set-Content -Path 'src/api/auth.ts' -Encoding utf8 -Value @'
import { api, tokenStore } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import type { LoginResponse } from '../types'

export async function login(email: string, password: string) {
  const { data } = await api.post<ApiEnvelope<LoginResponse>>('/api/auth/login', { email, password })
  if (!data.data.isAuthenticated || !data.data.token) {
    throw new Error(data.data.message || 'Login failed.')
  }
  tokenStore.set(data.data.token)
  return data.data
}

export function logout() {
  tokenStore.clear()
}
'@

Set-Content -Path 'src/api/maps.ts' -Encoding utf8 -Value @'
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

Set-Content -Path 'src/components/Layout.tsx' -Encoding utf8 -Value @'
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
          Valorant 5v5 — community tournaments
        </div>
      </footer>
    </div>
  )
}
'@

Set-Content -Path 'src/pages/HomePage.tsx' -Encoding utf8 -Value @'
import { Link } from 'react-router-dom'

export default function HomePage() {
  return (
    <section className="relative">
      <p className="font-display uppercase tracking-[0.3em] text-val-red text-sm">Tournaments</p>
      <h1 className="mt-3 text-5xl md:text-7xl leading-none">
        Compete.
        <br />
        <span className="text-val-red">Climb.</span>
      </h1>
      <p className="mt-6 max-w-xl text-val-muted">
        Register a squad, play the bracket, and see every result go up live.
      </p>

      <div className="mt-10 flex flex-wrap gap-3">
        <Link
          to="/admin/maps"
          className="chamfer bg-val-red px-6 py-3 font-display uppercase tracking-widest text-ink-deep hover:bg-val-red/90 transition-colors"
        >
          Manage maps
        </Link>
        <Link
          to="/login"
          className="chamfer border border-line px-6 py-3 font-display uppercase tracking-widest hover:border-val-red hover:text-val-red transition-colors"
        >
          Admin sign in
        </Link>
      </div>
    </section>
  )
}
'@

Set-Content -Path 'src/pages/LoginPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { login } from '../api/auth'
import { errorMessage } from '../lib/api'

export default function LoginPage() {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      await login(email, password)
      navigate('/admin/maps')
    } catch (err) {
      setError(err instanceof Error && !('response' in err) ? err.message : errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="max-w-md">
      <p className="font-display uppercase tracking-[0.3em] text-val-red text-sm">Admin</p>
      <h1 className="mt-3 text-4xl">Sign in</h1>

      <form onSubmit={onSubmit} className="mt-8 space-y-4">
        <label className="block">
          <span className="text-xs uppercase tracking-widest text-val-muted">Email</span>
          <input
            type="email"
            required
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            className="mt-2 w-full chamfer-sm bg-surface border border-line px-4 py-3 outline-none focus:border-val-red"
          />
        </label>

        <label className="block">
          <span className="text-xs uppercase tracking-widest text-val-muted">Password</span>
          <input
            type="password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            className="mt-2 w-full chamfer-sm bg-surface border border-line px-4 py-3 outline-none focus:border-val-red"
          />
        </label>

        {error && <p className="text-sm text-val-red">{error}</p>}

        <button
          type="submit"
          disabled={busy}
          className="chamfer w-full bg-val-red px-6 py-3 font-display uppercase tracking-widest text-ink-deep hover:bg-val-red/90 disabled:opacity-50 transition-colors"
        >
          {busy ? 'Signing in…' : 'Sign in'}
        </button>
      </form>
    </div>
  )
}
'@

Set-Content -Path 'src/pages/admin/MapsPage.tsx' -Encoding utf8 -Value @'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { createMap, mapsQuery, setMapStatus } from '../../api/maps'
import { errorMessage } from '../../lib/api'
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
        'chamfer-sm border bg-surface overflow-hidden transition-colors',
        map.isActive ? 'border-line' : 'border-line/50 opacity-50',
      ].join(' ')}
    >
      <div className="relative aspect-[16/10] bg-ink-deep">
        <img
          src={map.imageUrl}
          alt={map.name}
          loading="lazy"
          className="h-full w-full object-cover"
          onError={(e) => {
            e.currentTarget.style.visibility = 'hidden'
          }}
        />
        <span
          className={[
            'absolute left-0 top-0 px-2 py-1 font-display text-[10px] uppercase tracking-widest',
            map.isActive ? 'bg-val-red text-ink-deep' : 'bg-surface-2 text-val-muted',
          ].join(' ')}
        >
          {map.isActive ? 'Active' : 'Off'}
        </span>
      </div>

      <div className="flex items-center justify-between gap-3 px-4 py-3">
        <span className="font-display uppercase tracking-wider">{map.name}</span>
        <button
          onClick={() => mutation.mutate(!map.isActive)}
          disabled={mutation.isPending}
          className="text-xs uppercase tracking-widest text-val-muted hover:text-val-red disabled:opacity-50 transition-colors"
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

  return (
    <div>
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <p className="font-display uppercase tracking-[0.3em] text-val-red text-sm">Admin</p>
          <h1 className="mt-3 text-4xl">Maps</h1>
        </div>
        <p className="text-sm text-val-muted">
          <span className={activeCount === 7 ? 'text-val-red font-semibold' : 'text-val-white'}>
            {activeCount}
          </span>{' '}
          active / 7 needed for veto
        </p>
      </div>

      <form
        onSubmit={(e) => {
          e.preventDefault()
          setFormError('')
          createMutation.mutate()
        }}
        className="chamfer-sm mt-8 border border-line bg-surface p-4 flex flex-wrap items-end gap-3"
      >
        <label className="flex-1 min-w-40">
          <span className="text-xs uppercase tracking-widest text-val-muted">Name</span>
          <input
            required
            maxLength={60}
            value={name}
            onChange={(e) => setName(e.target.value)}
            placeholder="Ascent"
            className="mt-2 w-full chamfer-sm bg-ink border border-line px-3 py-2 outline-none focus:border-val-red"
          />
        </label>

        <label className="flex-[2] min-w-60">
          <span className="text-xs uppercase tracking-widest text-val-muted">Image URL</span>
          <input
            required
            maxLength={300}
            value={imageUrl}
            onChange={(e) => setImageUrl(e.target.value)}
            placeholder="https://…"
            className="mt-2 w-full chamfer-sm bg-ink border border-line px-3 py-2 outline-none focus:border-val-red"
          />
        </label>

        <button
          type="submit"
          disabled={createMutation.isPending}
          className="chamfer bg-val-red px-5 py-2 font-display uppercase tracking-widest text-ink-deep hover:bg-val-red/90 disabled:opacity-50 transition-colors"
        >
          {createMutation.isPending ? 'Adding…' : 'Add map'}
        </button>

        {formError && <p className="w-full text-sm text-val-red">{formError}</p>}
      </form>

      <div className="mt-8">
        {isLoading && <p className="text-val-muted">Loading…</p>}
        {isError && <p className="text-val-red">{errorMessage(error)}</p>}

        {data && data.length === 0 && (
          <p className="text-val-muted">No maps yet. Add the seven you want in the pool.</p>
        )}

        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {data?.map((map) => (
            <MapCard key={map.id} map={map} />
          ))}
        </div>
      </div>
    </div>
  )
}
'@

Set-Content -Path ".env" -Encoding utf8 -Value @'
VITE_API_URL=http://localhost:5002
'@

npm install

Write-Host ""
Write-Host "Done. Start the API on the http profile, then: npm run dev"
Write-Host "Sign in at http://localhost:5173/login and go to /admin/maps"
