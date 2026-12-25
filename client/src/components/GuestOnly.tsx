import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router-dom'
import { useSession } from '../lib/session'
import { safeReturnTo } from '../lib/returnTo'

/**
 * Auth pages (login, register, forgot password) are for signed out visitors only.
 * A signed in user who lands on one goes straight back into the site — to where
 * they were headed before being sent here, when that is known. This redirect is
 * the one that actually fires after signing in: setting the session re-renders
 * this guard synchronously, ahead of the login page's own navigate(), so
 * sending everyone to the home page here would discard the return path.
 */
export default function GuestOnly({ children }: { children: ReactNode }) {
  const user = useSession()
  const location = useLocation()
  if (user) {
    const destination = safeReturnTo(location.search, location.state)
      ?? (user.role === 'Admin' ? '/admin/maps' : '/')
    return <Navigate to={destination} replace />
  }
  return <>{children}</>
}
