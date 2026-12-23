import type { ReactNode } from 'react'
import { Navigate } from 'react-router-dom'
import { useSession } from '../lib/session'

/**
 * Auth pages (login, register, forgot password) are for signed out visitors only.
 * A signed in user who lands on one goes straight back into the site.
 */
export default function GuestOnly({ children }: { children: ReactNode }) {
  const user = useSession()
  if (user) return <Navigate to={user.role === 'Admin' ? '/admin/maps' : '/'} replace />
  return <>{children}</>
}