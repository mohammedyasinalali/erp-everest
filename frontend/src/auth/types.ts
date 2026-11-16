export type Role = 'Admin' | 'Staff' | 'Agent'

export interface CurrentUser {
  id: string
  fullName: string
  email: string
  role: Role
  agentId: string | null
  preferredLanguage: string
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
}

/** Where each role lands after signing in. */
export function homeFor(role: Role): string {
  return role === 'Agent' ? '/portal' : '/'
}
