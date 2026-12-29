import { Navigate, Outlet } from 'react-router'
import { useAuth } from './context'
import { can, isManager, type Permission } from './types'

/**
 * Child routes only for someone holding the permission their page needs: anyone else typing the address lands on the
 * home page instead of a page that can only fail. Sits inside RequireRole, which has already signed them in.
 */
export default function RequirePermission({ permission }: { permission: Permission }) {
  const { state } = useAuth()
  if (state.status !== 'authenticated') return null
  return can(state.user, permission) ? <Outlet /> : <Navigate to="/" replace />
}

/** The same for the pages of managers and the management. */
export function RequireManager() {
  const { state } = useAuth()
  if (state.status !== 'authenticated') return null
  return isManager(state.user) ? <Outlet /> : <Navigate to="/" replace />
}
