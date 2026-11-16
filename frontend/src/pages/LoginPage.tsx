import { useState, type FormEvent } from 'react'
import { Navigate, useLocation } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { homeFor, type LoginError } from '../auth/types'
import LanguageSwitcher from '../components/LanguageSwitcher'
import styles from './LoginPage.module.css'

export default function LoginPage() {
  const { t } = useTranslation()
  const { state, login } = useAuth()
  const location = useLocation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const [error, setError] = useState<LoginError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  if (state.status === 'loading') return null

  if (state.status === 'authenticated') {
    const from = (location.state as { from?: string } | null)?.from
    const home = homeFor(state.user.role)
    // Only go back to the page they came from if it belongs to their side of the app.
    const target = from && (state.user.role === 'Agent') === from.startsWith('/portal') ? from : home
    return <Navigate to={target} replace />
  }

  async function onSubmit(e: FormEvent) {
    e.preventDefault()
    setSubmitting(true)
    setError(await login(email.trim(), password, rememberMe))
    setSubmitting(false)
  }

  return (
    <div className={styles.page}>
      <div className={styles.lang}>
        <LanguageSwitcher />
      </div>
      <form className={styles.card} onSubmit={(e) => void onSubmit(e)} noValidate={false}>
        <div className={styles.logo}>
          EVEREST <span>EDU</span>
        </div>
        <h1>{t('auth.title')}</h1>
        <p className="muted">{t('auth.subtitle')}</p>

        {error && (
          <p className={styles.error} role="alert">
            {t(`auth.errors.${error}`)}
          </p>
        )}

        <label className={styles.field}>
          <span>{t('auth.email')}</span>
          <input
            type="email"
            dir="ltr"
            autoComplete="username"
            required
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />
        </label>

        <label className={styles.field}>
          <span>{t('auth.password')}</span>
          <input
            type="password"
            dir="ltr"
            autoComplete="current-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>

        <label className={styles.remember}>
          <input type="checkbox" checked={rememberMe} onChange={(e) => setRememberMe(e.target.checked)} />
          {t('auth.rememberMe')}
        </label>

        <button type="submit" className={styles.submit} disabled={submitting}>
          {submitting ? t('auth.signingIn') : t('auth.signIn')}
        </button>
      </form>
    </div>
  )
}
