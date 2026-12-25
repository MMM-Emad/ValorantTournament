import type { ReactNode } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import { useSession } from '../lib/session'
import { useAdminScope } from '../lib/adminScope'

export default function ProtectedRoute({
  children,
  adminOnly = false,
  staffOnly = false,
}: {
  children: ReactNode
  adminOnly?: boolean
  staffOnly?: boolean
}) {
  const location = useLocation()
  const user = useSession()
  const scope = useAdminScope()

  if (!user) {
    const from = location.pathname + location.search + location.hash
    return <Navigate to="/login" replace state={{ from }} />
  }

  // adminOnly is the main-admin screens; staffOnly is the tournament admin area,
  // which a tournament admin reaches for the tournaments they were given.
  if (staffOnly && !scope.isMainAdmin && !scope.loaded) {
    return (
      <div className="mx-auto max-w-3xl px-5 py-24 text-center">
        <p className="label">Loading</p>
        <p className="mt-4 text-sm text-val-muted">Checking what you run.</p>
      </div>
    )
  }

  // The scope load failed (network, a recycling server): say so and offer a
  // retry instead of a permanent 403 for someone who may well be an admin.
  if (staffOnly && !scope.isMainAdmin && scope.loadError) {
    return (
      <div className="mx-auto max-w-3xl px-5 py-24 text-center">
        <p className="label">Connection</p>
        <h1 className="mt-4 text-5xl">Could not check your access</h1>
        <p className="mt-4 text-sm text-val-muted">
          The request failed before we could see which tournaments you run.
        </p>
        <p className="mt-6 text-sm">
          <button
            type="button"
            onClick={scope.reload}
            className="text-val-red underline-offset-4 hover:underline"
          >
            Try again
          </button>
        </p>
      </div>
    )
  }

  const denied =
    (adminOnly && user.role !== 'Admin') ||
    (staffOnly && !scope.isMainAdmin && scope.tournamentIds.length === 0)

  if (denied) {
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