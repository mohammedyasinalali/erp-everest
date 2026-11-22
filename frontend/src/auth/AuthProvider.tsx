import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, ApiError } from '../lib/api'
import { AuthContext } from './context'
import type { AuthState, CurrentUser, LoginError } from './types'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: 'loading', user: null })
  const queryClient = useQueryClient()

  useEffect(() => {
    const controller = new AbortController()
    api
      .get<CurrentUser>('/auth/me', { signal: controller.signal })
      .then((user) => setState({ status: 'authenticated', user }))
      .catch(() => {
        if (!controller.signal.aborted) setState({ status: 'anonymous', user: null })
      })
    return () => controller.abort()
  }, [])

  const login = useCallback(async (email: string, password: string, rememberMe: boolean): Promise<LoginError | null> => {
    try {
      const user = await api.post<CurrentUser>('/auth/login', { email, password, rememberMe })
      // Nothing loaded for the previous user may show for this one.
      queryClient.clear()
      setState({ status: 'authenticated', user })
      return null
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 429) return 'rate_limited'
        return err.code === 'locked_out' ? 'locked_out' : 'invalid_credentials'
      }
      return 'network'
    }
  }, [queryClient])

  const logout = useCallback(async () => {
    try {
      await api.post('/auth/logout')
    } finally {
      setState({ status: 'anonymous', user: null })
      queryClient.clear()
    }
  }, [queryClient])

  const passwordChanged = useCallback(() => {
    setState((s) => (s.status === 'authenticated' ? { ...s, user: { ...s.user, mustChangePassword: false } } : s))
  }, [])

  const value = useMemo(() => ({ state, login, logout, passwordChanged }), [state, login, logout, passwordChanged])
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
