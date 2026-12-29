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
import MatchPage from './pages/MatchPage'
import VetoPage from './pages/VetoPage'
import TournamentsAdminPage from './pages/admin/TournamentsAdminPage'
import MapsPage from './pages/admin/MapsPage'
import AdminsPage from './pages/admin/AdminsPage'
import PlayersPage from './pages/admin/PlayersPage'
import TicketsPage from './pages/admin/TicketsPage'
import SupportPage from './pages/SupportPage'
import GuestTicketPage from './pages/GuestTicketPage'
import FeedbackPage from './pages/FeedbackPage'
import { AdminScopeProvider } from './lib/adminScope'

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
        <Route path="matches/:id" element={<MatchPage />} />
        <Route path="contact" element={<ContactPage />} />
        <Route path="feedback" element={<FeedbackPage />} />

        <Route
          path="matches/:id/veto"
          element={
            <ProtectedRoute>
              <VetoPage />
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
              <TournamentsAdminPage />
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/players"
          element={
            <ProtectedRoute staffOnly>
              <PlayersPage />
            </ProtectedRoute>
          }
        />
        <Route
          path="admin/tickets"
          element={
            <ProtectedRoute staffOnly>
              <TicketsPage />
            </ProtectedRoute>
          }
        />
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

        <Route path="admin/feedback" element={<Navigate to="/feedback" replace />} />

        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
    </AdminScopeProvider>
    </ErrorBoundary>
  )
}