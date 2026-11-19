export type Role = 'Admin' | 'Staff' | 'Agent'

export interface CurrentUser {
  id: string
  fullName: string
  email: string
  role: Role
  agentId: string | null
  preferredLanguage: string
  /** The admin chose this user's password; they must pick their own before using the app. */
  mustChangePassword: boolean
  /** Admins, and staff working in Human Resources (they manage the work calendar). */
  isHr?: boolean
}

export type LoginError = 'invalid_credentials' | 'locked_out' | 'rate_limited' | 'network'

export type AuthState =
  | { status: 'loading'; user: null }
  | { status: 'anonymous'; user: null }
  | { status: 'authenticated'; user: CurrentUser }

export interface AuthContextValue {
  state: AuthState
  login: (email: string, password: string, rememberMe: boolean) => Promise<LoginError | null>
  logout: () => Promise<void>
  /** Call after the user changed their own password. */
  passwordChanged: () => void
}

/** Where each role lands after signing in. */
export function homeFor(role: Role): string {
  return role === 'Agent' ? '/portal' : '/'
}
