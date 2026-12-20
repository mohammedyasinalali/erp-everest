import { useState, type FormEvent } from 'react'
import { Navigate, useLocation } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { homeFor, type LoginError, type TwoFactorError } from '../auth/types'
import CompanyLogo from '../components/CompanyLogo'
import LanguageSwitcher from '../components/LanguageSwitcher'
import styles from './LoginPage.module.css'

export default function LoginPage() {
  const { t } = useTranslation()
  const { state, login, loginTwoFactor } = useAuth()
  const location = useLocation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const [error, setError] = useState<LoginError | null>(null)
  const [submitting, setSubmitting] = useState(false)
  // Second step: the password was right and the account uses an authenticator app.
  const [askCode, setAskCode] = useState(false)
  const [code, setCode] = useState('')
  const [useRecovery, setUseRecovery] = useState(false)
  const [codeError, setCodeError] = useState<TwoFactorError | null>(null)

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
    const result = await login(email.trim(), password, rememberMe)
    setSubmitting(false)
    if (result === 'two_factor') {
      setAskCode(true)
      setCode('')
      setCodeError(null)
      setError(null)
    } else {
      setError(result)
    }
  }

  async function onSubmitCode(e: FormEvent) {
    e.preventDefault()
    setSubmitting(true)
    const result = await loginTwoFactor(code.trim(), useRecovery)
    setSubmitting(false)
    if (result === 'expired') {
      // Took too long: start again from the password.
      setAskCode(false)
      setPassword('')
      setError(null)
    }
    setCodeError(result)
  }

  if (askCode) {
    return (
      <div className={styles.page}>
        <div className={styles.lang}>
          <LanguageSwitcher />
        </div>
        <form className={styles.card} onSubmit={(e) => void onSubmitCode(e)}>
          <CompanyLogo className={styles.logo} imageClassName={styles.logoImage} alone />
          <h1>{t('twoFactor.loginTitle')}</h1>
          <p className="muted">{useRecovery ? t('twoFactor.recoveryHint') : t('twoFactor.codeHint')}</p>

          {codeError && (
            <p className={styles.error} role="alert">
              {t(`twoFactor.errors.${codeError}`)}
            </p>
          )}

          <label className={styles.field}>
            <span>{useRecovery ? t('twoFactor.recoveryCode') : t('twoFactor.code')}</span>
            <input
              dir="ltr"
              required
              autoFocus
              autoComplete="one-time-code"
              inputMode={useRecovery ? 'text' : 'numeric'}
              maxLength={20}
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
          </label>

          <button type="submit" className={styles.submit} disabled={submitting}>
            {submitting ? t('auth.signingIn') : t('twoFactor.verify')}
          </button>
          <p style={{ textAlign: 'center', margin: '16px 0 0', display: 'flex', gap: 16, justifyContent: 'center' }}>
            <button
              type="button"
              className="link-btn"
              onClick={() => {
                setUseRecovery(!useRecovery)
                setCode('')
                setCodeError(null)
              }}
            >
              {useRecovery ? t('twoFactor.useApp') : t('twoFactor.useRecovery')}
            </button>
            <button type="button" className="link-btn" onClick={() => setAskCode(false)}>
              {t('common.back')}
            </button>
          </p>
        </form>
      </div>
    )
  }

  return (
    <div className={styles.page}>
      <div className={styles.lang}>
        <LanguageSwitcher />
      </div>
      <form className={styles.card} onSubmit={(e) => void onSubmit(e)} noValidate={false}>
        <CompanyLogo className={styles.logo} imageClassName={styles.logoImage} alone />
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
