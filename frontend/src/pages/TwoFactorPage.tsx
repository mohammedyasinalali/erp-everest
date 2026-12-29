import { useState } from 'react'
import { Navigate, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { homeFor } from '../auth/types'
import Form, { FormAlert, type FormProblem } from '../components/Form'
import LanguageSwitcher from '../components/LanguageSwitcher'
import { api } from '../lib/api'
import { refused } from '../lib/refusal'
import styles from './LoginPage.module.css'

interface Setup {
  sharedKey: string
  authenticatorUri: string
}

/**
 * Turn on two-step sign-in with an authenticator app (Google Authenticator, Microsoft
 * Authenticator…). Required right after signing in for management and accounting; anyone else
 * reaches it from settings.
 */
export default function TwoFactorPage() {
  const { t } = useTranslation()
  const { state, logout, twoFactorChanged } = useAuth()
  const navigate = useNavigate()
  const [setup, setSetup] = useState<Setup | null>(null)
  const [code, setCode] = useState('')
  const [codes, setCodes] = useState<string[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [busy, setBusy] = useState(false)

  if (state.status === 'loading') return null
  if (state.status === 'anonymous') return <Navigate to="/login" replace />
  if (state.user.mustChangePassword) return <Navigate to="/change-password" replace />
  const forced = state.user.mustSetUpTwoFactor === true
  const home = homeFor(state.user.role)
  if (state.user.twoFactorEnabled && !codes) return <Navigate to={home} replace />

  async function start() {
    setBusy(true)
    setError(null)
    try {
      setSetup(await api.post<Setup>('/auth/two-factor/setup'))
    } catch {
      setError(t('common.saveError'))
    } finally {
      setBusy(false)
    }
  }

  async function enable() {
    setBusy(true)
    setProblem(null)
    try {
      const result = await api.post<{ codes: string[] }>('/auth/two-factor/enable', { code: code.trim() })
      setCodes(result.codes)
    } catch (err) {
      setProblem(refused(err, t, { code: t('twoFactor.errors.invalid_code') }))
    } finally {
      setBusy(false)
    }
  }

  function finish() {
    twoFactorChanged(true)
    void navigate(home, { replace: true })
  }

  return (
    <div className={styles.page}>
      <div className={styles.lang}>
        <LanguageSwitcher />
      </div>
      <div className={styles.card}>
        <div className={styles.logo}>
          EVEREST <span>EDU</span>
        </div>

        {codes ? (
          <>
            <h1>{t('twoFactor.codesTitle')}</h1>
            <p className="muted">{t('twoFactor.codesBody')}</p>
            <ul dir="ltr" aria-label={t('twoFactor.codesTitle')} style={{ columns: 2, fontFamily: 'ui-monospace, monospace', padding: 0, listStyle: 'none', margin: '0 0 16px' }}>
              {codes.map((c) => (
                <li key={c}>{c}</li>
              ))}
            </ul>
            <button type="button" className={styles.submit} onClick={finish}>
              {t('twoFactor.codesDone')}
            </button>
          </>
        ) : (
          <>
            <h1>{t('twoFactor.setupTitle')}</h1>
            <p className="muted">{forced ? t('twoFactor.setupForced', { name: state.user.fullName }) : t('twoFactor.setupIntro')}</p>

            {error && (
              <p className={styles.error} role="alert">
                {error}
              </p>
            )}

            {!setup ? (
              <>
                <p>{t('twoFactor.step1')}</p>
                <button type="button" className={styles.submit} disabled={busy} onClick={() => void start()}>
                  {t('twoFactor.start')}
                </button>
              </>
            ) : (
              <Form onSubmit={() => void enable()} problem={problem} ownAlert>
                <p>{t('twoFactor.step2')}</p>
                <p>
                  <a className="btn" href={setup.authenticatorUri}>
                    {t('twoFactor.openApp')}
                  </a>
                </p>
                <div className={styles.field}>
                  <span>{t('twoFactor.keyLabel')}</span>
                  <output dir="ltr" style={{ fontFamily: 'ui-monospace, monospace', fontSize: 18, userSelect: 'all' }}>
                    {setup.sharedKey}
                  </output>
                </div>
                <label className={styles.field}>
                  <span>{t('twoFactor.step3')}</span>
                  <input
                    name="code"
                    dir="ltr"
                    required
                    autoComplete="one-time-code"
                    inputMode="numeric"
                    maxLength={8}
                    value={code}
                    onChange={(e) => setCode(e.target.value)}
                  />
                </label>
                <FormAlert className={styles.error} />
                <button type="submit" className={styles.submit} disabled={busy}>
                  {t('twoFactor.enable')}
                </button>
              </Form>
            )}
          </>
        )}

        {!codes && (
          <p style={{ textAlign: 'center', margin: '16px 0 0' }}>
            {forced ? (
              <button type="button" className="link-btn" onClick={() => void logout()}>
                {t('auth.logout')}
              </button>
            ) : (
              <button type="button" className="link-btn" onClick={() => void navigate(home)}>
                {t('common.cancel')}
              </button>
            )}
          </p>
        )}
      </div>
    </div>
  )
}
