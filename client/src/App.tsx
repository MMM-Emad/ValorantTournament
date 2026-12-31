import { Suspense, lazy, type ReactNode } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import Layout from './components/Layout'
import ErrorBoundary from './components/ErrorBoundary'
import GuestOnly from './components/GuestOnly'
import ProtectedRoute from './components/ProtectedRoute'
import HomePage from './pages/HomePage'
import LoginPage from './pages/LoginPage'
import RegisterPage from './pages/RegisterPage'
import ForgotPasswordPage from './pages/ForgotPasswordPage'
import ResetPasswordPage from './pages/ResetPasswordPage'
import TournamentsPage from './pages/TournamentsPage'
import TeamPage from './pages/TeamPage'
import InvitesPage from './pages/InvitesPage'
import ProfilePage from './pages/ProfilePage'
import ContactPage from './pages/ContactPage'
import TournamentDetailPage from './pages/TournamentDetailPage'
import { PanelSkeleton, SkeletonRegion } from './components/ui'
import SupportPage from './pages/SupportPage'
import GuestTicketPage from './pages/GuestTicketPage'
import FeedbackPage from './pages/FeedbackPage'
import { AdminScopeProvider } from './lib/adminScope'

// Code-split the heavy, rarely-first pages out of the main bundle: the
// admin screens (most visitors never open them), the match room (chat +
// SignalR) and the veto. Public landing pages stay eager so first paint
// needs no second fetch. Each lazy page sits inside its route element
// (inside ProtectedRoute where there is one), so a guest bounced to
// /login never downloads the chunk, and the layout stays up while it loads.
const MatchPage = lazy(() => import('./pages/MatchPage'))
const VetoPage = lazy(() => import('./pages/VetoPage'))
const TournamentsAdminPage = lazy(() => import('./pages/admin/TournamentsAdminPage'))
const MapsPage = lazy(() => import('./pages/admin/MapsPage'))
const AdminsPage = lazy(() => import('./pages/admin/AdminsPage'))
const PlayersPage = lazy(() => import('./pages/admin/PlayersPage'))
const TicketsPage = lazy(() => import('./pages/admin/TicketsPage'))

function LazyPage({ children }: { children: ReactNode }) {
  return (
    <Suspense
      fallback={
        <div className="mx-auto max-w-6xl px-5 py-14">
          <SkeletonRegion label="Loading page">
            <PanelSkeleton lines={5} />
          </SkeletonRegion>
        </div>
      }
    >
      {children}
    </Suspense>
  )
}

export default function App() {
  return (
    // Outermost, around the whole route tree: a crash in the layout itself
    // is caught too, and the fallback stands alone without it.
    <ErrorBoundary>
    <AdminScopeProvider>
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="tournaments" element={<TournamentsPage />} />
        <Route path="tournaments/:slug" element={<TournamentDetailPage />} />
        <Route path="matches/:id" element={<LazyPage><MatchPage /></LazyPage>} />
        <Route path="contact" element={<ContactPage />} />
        <Route path="feedback" element={<FeedbackPage />} />

        <Route
          path="matches/:id/veto"
          element={
            <ProtectedRoute>
              <LazyPage><VetoPage /></LazyPage>
            </ProtectedRoute>
          }
        />

        <Route path="team" element={<TeamPage />} />

        <Route
          path="profile"
          element={
            <ProtectedRoute>
              <ProfilePage />
            </ProtectedRoute>
          }
        />

        {/* Support is public: signed out it is the guest ticket form for
            someone who cannot get into their account at all. */}
        <Route path="support" element={<SupportPage />} />
        <Route path="support/guest" element={<GuestTicketPage />} />
        {/* Links emailed before the token moved into the hash. */}
        <Route path="support/guest/:token" element={<GuestTicketPage />} />

        <Route
          path="invites"
          element={
            <ProtectedRoute>
              <InvitesPage />
            </ProtectedRoute>
          }
        />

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
        <Route
          path="forgot-password"
          element={
            <GuestOnly>
              <ForgotPasswordPage />
            </GuestOnly>
          }
        />
        <Route
          path="reset-password"
          element={
            <GuestOnly>
              <ResetPasswordPage />
            </GuestOnly>
          }
        />

        <Route
          path="admin/tournaments"
          element={
            <ProtectedRoute staffOnly>
              <LazyPage><TournamentsAdminPage /></LazyPage>
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/players"
          element={
            <ProtectedRoute staffOnly>
              <LazyPage><PlayersPage /></LazyPage>
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/tickets"
          element={
            <ProtectedRoute staffOnly>
              <LazyPage><TicketsPage /></LazyPage>
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/maps"
          element={
            <ProtectedRoute adminOnly>
              <LazyPage><MapsPage /></LazyPage>
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/admins"
          element={
            <ProtectedRoute adminOnly>
              <LazyPage><AdminsPage /></LazyPage>
            </ProtectedRoute>
          }
        />

        <Route path="admin/feedback" element={<Navigate to="/feedback" replace />} />

        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
    </AdminScopeProvider>
    </ErrorBoundary>
  )
}