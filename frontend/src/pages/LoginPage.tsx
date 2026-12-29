import { useState } from 'react'
import { Navigate, useLocation } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { homeFor } from '../auth/types'
import CompanyLogo from '../components/CompanyLogo'
import Form, { FormAlert, type FormProblem } from '../components/Form'
import LanguageSwitcher from '../components/LanguageSwitcher'
import styles from './LoginPage.module.css'

export default function LoginPage() {
  const { t } = useTranslation()
  const { state, login, loginTwoFactor } = useAuth()
  const location = useLocation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  // Of whichever step is on. A wrong email or password is one message: which of the two it was is never said.
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [submitting, setSubmitting] = useState(false)
  // Second step: the password was right and the account uses an authenticator app.
  const [askCode, setAskCode] = useState(false)
  const [code, setCode] = useState('')
  const [useRecovery, setUseRecovery] = useState(false)

  if (state.status === 'loading') return null

  if (state.status === 'authenticated') {
    const from = (location.state as { from?: string } | null)?.from
    const home = homeFor(state.user.role)
    // Only go back to the page they came from if it belongs to their side of the app.
    const target = from && (state.user.role === 'Agent') === from.startsWith('/portal') ? from : home
    return <Navigate to={target} replace />
  }

  async function onSubmit() {
    setSubmitting(true)
    const result = await login(email.trim(), password, rememberMe)
    setSubmitting(false)
    if (result === 'two_factor') {
      setAskCode(true)
      setCode('')
      setProblem(null)
    } else {
      setProblem(result && { text: t(`auth.errors.${result}`) })
    }
  }

  async function onSubmitCode() {
    setSubmitting(true)
    const result = await loginTwoFactor(code.trim(), useRecovery)
    setSubmitting(false)
    if (result === 'expired') {
      // Took too long: start again from the password.
      setAskCode(false)
      setPassword('')
    }
    const text = result && t(`twoFactor.errors.${result}`)
    setProblem(text ? (result === 'invalid_code' ? { fields: { code: text } } : { text }) : null)
  }

  if (askCode) {
    return (
      <div className={styles.page}>
        <div className={styles.lang}>
          <LanguageSwitcher />
        </div>
        <Form key="code" className={styles.card} onSubmit={() => void onSubmitCode()} problem={problem} ownAlert>
          <CompanyLogo className={styles.logo} imageClassName={styles.logoImage} alone />
          <h1>{t('twoFactor.loginTitle')}</h1>
          <p className="muted">{useRecovery ? t('twoFactor.recoveryHint') : t('twoFactor.codeHint')}</p>

          <FormAlert className={styles.error} />

          <label className={styles.field}>
            <span>{useRecovery ? t('twoFactor.recoveryCode') : t('twoFactor.code')}</span>
            <input
              name="code"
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
                setProblem(null)
              }}
            >
              {useRecovery ? t('twoFactor.useApp') : t('twoFactor.useRecovery')}
            </button>
            <button type="button" className="link-btn" onClick={() => { setProblem(null); setAskCode(false) }}>
              {t('common.back')}
            </button>
          </p>
        </Form>
      </div>
    )
  }

  return (
    <div className={styles.page}>
      <div className={styles.lang}>
        <LanguageSwitcher />
      </div>
      <Form key="password" className={styles.card} onSubmit={() => void onSubmit()} problem={problem} ownAlert>
        <CompanyLogo className={styles.logo} imageClassName={styles.logoImage} alone />
        <h1>{t('auth.title')}</h1>
        <p className="muted">{t('auth.subtitle')}</p>

        <FormAlert className={styles.error} />

        <label className={styles.field}>
          <span>{t('auth.email')}</span>
          <input
            name="email"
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
            name="password"
            type="password"
            dir="ltr"
            autoComplete="current-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>

        <label className={styles.remember}>
          <input name="rememberMe" type="checkbox" checked={rememberMe} onChange={(e) => setRememberMe(e.target.checked)} />
          {t('auth.rememberMe')}
        </label>

        <button type="submit" className={styles.submit} disabled={submitting}>
          {submitting ? t('auth.signingIn') : t('auth.signIn')}
        </button>
      </Form>
    </div>
  )
}
