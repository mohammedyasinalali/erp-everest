import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { applyPreferredLanguage } from '../i18n'
import { api, ApiError } from '../lib/api'
import { AuthContext } from './context'
import type { NotificationsResponse } from '../notifications/api'
import type { AuthState, CurrentUser, LoginResult, TwoFactorError } from './types'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: 'loading', user: null })
  const queryClient = useQueryClient()

  useEffect(() => {
    const controller = new AbortController()
    api
      .get<CurrentUser>('/auth/me', { signal: controller.signal })
      // Not the profile language here: on a reload the language the user last picked stays.
      .then((user) => setState({ status: 'authenticated', user }))
      .catch(() => {
        if (!controller.signal.aborted) setState({ status: 'anonymous', user: null })
      })
    return () => controller.abort()
  }, [])

  const signedIn = useCallback((user: CurrentUser) => {
    // Nothing loaded for the previous user may show for this one.
    queryClient.clear()
    applyPreferredLanguage(user.preferredLanguage)
    setState({ status: 'authenticated', user })
  }, [queryClient])

  const login = useCallback(async (email: string, password: string, rememberMe: boolean): Promise<LoginResult> => {
    try {
      signedIn(await api.post<CurrentUser>('/auth/login', { email, password, rememberMe }))
      return null
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 429) return 'rate_limited'
        if (err.code === 'two_factor_required') return 'two_factor'
        return err.code === 'locked_out' ? 'locked_out' : 'invalid_credentials'
      }
      return 'network'
    }
  }, [signedIn])

  const loginTwoFactor = useCallback(async (code: string, isRecoveryCode: boolean): Promise<TwoFactorError | null> => {
    try {
      signedIn(await api.post<CurrentUser>('/auth/login/two-factor', { code, isRecoveryCode }))
      return null
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 429) return 'rate_limited'
        if (err.code === 'locked_out') return 'locked_out'
        return err.code === 'two_factor_expired' ? 'expired' : 'invalid_code'
      }
      return 'network'
    }
  }, [signedIn])

  const logout = useCallback(async () => {
    try {
      await api.post('/auth/logout')
    } finally {
      setState({ status: 'anonymous', user: null })
    }
  }, [])

  // Signed out, by the button or an ended session: forget everything loaded. Only once the pages are gone, since one
  // still on screen would load its data again.
  const wasSignedIn = useRef(false)
  useEffect(() => {
    if (wasSignedIn.current && state.status === 'anonymous') queryClient.clear()
    wasSignedIn.current = state.status === 'authenticated'
  }, [state.status, queryClient])

  // A request made with an expired or ended session (401) signs the user out here too, so the app goes to the
  // login page instead of showing load errors. A 403 password_change_required sends them to change it.
  useEffect(() => {
    if (state.status !== 'authenticated') return
    const onError = (error: unknown) => {
      if (!(error instanceof ApiError)) return
      if (error.status === 401) {
        setState({ status: 'anonymous', user: null })
      } else if (error.status === 403 && error.code === 'password_change_required') {
        setState((s) => (s.status === 'authenticated' ? { ...s, user: { ...s.user, mustChangePassword: true } } : s))
      } else if (error.status === 403 && error.code === 'two_factor_setup_required') {
        setState((s) => (s.status === 'authenticated' ? { ...s, user: { ...s.user, mustSetUpTwoFactor: true } } : s))
      }
    }
    // Permissions given or taken back while the app is open: what it shows follows, without signing in again.
    let latest: string | null | undefined
    const onNotifications = ({ items }: NotificationsResponse) => {
      const id = items.find((n) => n.type === 'PermissionsGranted' || n.type === 'PermissionsRevoked')?.id ?? null
      if (latest !== undefined && id !== null && id !== latest) {
        api.get<CurrentUser>('/auth/me').then((user) => setState({ status: 'authenticated', user }), () => undefined)
      }
      latest = id
    }
    const unsubscribeQueries = queryClient.getQueryCache().subscribe((event) => {
      if (event.type === 'updated' && event.action.type === 'success' && event.query.queryKey[0] === 'notifications') {
        onNotifications(event.query.state.data as NotificationsResponse)
      }
      if (event.type === 'updated' && event.action.type === 'error') onError(event.action.error)
    })
    const unsubscribeMutations = queryClient.getMutationCache().subscribe((event) => {
      if (event.type === 'updated' && event.action.type === 'error') onError(event.action.error)
    })
    return () => {
      unsubscribeQueries()
      unsubscribeMutations()
    }
  }, [state.status, queryClient])

  // Printing happens in the browser alone, so the app tells the activity log (R10-03).
  useEffect(() => {
    if (state.status !== 'authenticated') return
    const printed = () => void api.post('/audit/print', { path: window.location.pathname }).catch(() => undefined)
    window.addEventListener('beforeprint', printed)
    return () => window.removeEventListener('beforeprint', printed)
  }, [state.status])

  const passwordChanged = useCallback(() => {
    setState((s) => (s.status === 'authenticated' ? { ...s, user: { ...s.user, mustChangePassword: false } } : s))
  }, [])

  const twoFactorChanged = useCallback((enabled: boolean) => {
    setState((s) =>
      s.status === 'authenticated'
        ? { ...s, user: { ...s.user, twoFactorEnabled: enabled, mustSetUpTwoFactor: enabled ? false : s.user.mustSetUpTwoFactor } }
        : s,
    )
  }, [])

  const value = useMemo(
    () => ({ state, login, loginTwoFactor, logout, passwordChanged, twoFactorChanged }),
    [state, login, loginTwoFactor, logout, passwordChanged, twoFactorChanged],
  )
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
