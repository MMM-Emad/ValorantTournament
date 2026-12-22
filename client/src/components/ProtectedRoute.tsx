import type { ReactNode } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import { session } from '../lib/session'
import { useAdminScope } from '../lib/adminScope'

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