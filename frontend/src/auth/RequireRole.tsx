import { Navigate, Outlet, useLocation } from 'react-router'
import { useAuth } from './context'
import { homeFor, type Role } from './types'

/** Renders child routes only for signed-in users with one of the given roles. */
export default function RequireRole({ roles }: { roles: Role[] }) {
  const { state } = useAuth()
  const location = useLocation()

  if (state.status === 'loading') return null

  if (state.status === 'anonymous') {
    return <Navigate to="/login" replace state={{ from: location.pathname }} />
  }

  if (!roles.includes(state.user.role)) {
    return <Navigate to={homeFor(state.user.role)} replace />
  }

  return <Outlet />
}
