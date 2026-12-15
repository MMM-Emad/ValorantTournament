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
import TeamPage from './pages/TeamPage'
import InvitesPage from './pages/InvitesPage'
import ContactPage from './pages/ContactPage'
import TournamentDetailPage from './pages/TournamentDetailPage'
import MatchPage from './pages/MatchPage'
import VetoPage from './pages/VetoPage'
import TournamentsAdminPage from './pages/admin/TournamentsAdminPage'
import MapsPage from './pages/admin/MapsPage'
import AdminsPage from './pages/admin/AdminsPage'
import FeedbackPage from './pages/admin/FeedbackPage'

export default function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="tournaments" element={<TournamentsPage />} />
        <Route path="tournaments/:slug" element={<TournamentDetailPage />} />
        <Route path="matches/:id" element={<MatchPage />} />
        <Route path="contact" element={<ContactPage />} />

        <Route
          path="matches/:id/veto"
          element={
            <ProtectedRoute>
              <VetoPage />
            </ProtectedRoute>
          }
        />

        <Route
          path="team"
          element={
            <ProtectedRoute>
              <TeamPage />
            </ProtectedRoute>
          }
        />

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
          path="admin/tournaments"
          element={
            <ProtectedRoute adminOnly>
              <TournamentsAdminPage />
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

        <Route
          path="admin/feedback"
          element={
            <ProtectedRoute adminOnly>
              <FeedbackPage />
            </ProtectedRoute>
          }
        />

        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  )
}