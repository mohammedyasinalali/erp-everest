import { useState, type FormEvent } from 'react'
import { Navigate, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { homeFor } from '../auth/types'
import LanguageSwitcher from '../components/LanguageSwitcher'
import { api, ApiError } from '../lib/api'
import { passwordProblems } from '../lib/password'
import styles from './LoginPage.module.css'

/**
 * Change your own password. Required right after signing in with a password an admin chose;
 * also reachable any time from the user card.
 */
export default function ChangePasswordPage() {
  const { t } = useTranslation()
  const { state, logout, passwordChanged } = useAuth()
  const navigate = useNavigate()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [confirm, setConfirm] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  if (state.status === 'loading') return null
  if (state.status === 'anonymous') return <Navigate to="/login" replace />
  const forced = state.user.mustChangePassword
  const home = homeFor(state.user.role)

  async function onSubmit(e: FormEvent) {
    e.preventDefault()
    const problems = passwordProblems(next)
    if (problems.length > 0) return setError(t('password.rules'))
    if (next !== confirm) return setError(t('password.mismatch'))
    if (next === current) return setError(t('password.same'))

    setSaving(true)
    setError(null)
    try {
      await api.post('/auth/change-password', { currentPassword: current, newPassword: next })
      passwordChanged()
      void navigate(home, { replace: true })
    } catch (err) {
      setError(err instanceof ApiError && err.status === 400 ? t('password.wrongCurrent') : t('common.saveError'))
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className={styles.page}>
      <div className={styles.lang}>
        <LanguageSwitcher />
      </div>
      <form className={styles.card} onSubmit={(e) => void onSubmit(e)}>
        <div className={styles.logo}>
          EVEREST <span>EDU</span>
        </div>
        <h1>{forced ? t('password.forcedTitle') : t('password.title')}</h1>
        <p className="muted">{forced ? t('password.forcedSubtitle', { name: state.user.fullName }) : t('password.subtitle')}</p>

        {error && (
          <p className={styles.error} role="alert">
            {error}
          </p>
        )}

        <label className={styles.field}>
          <span>{forced ? t('password.temporary') : t('password.current')}</span>
          <input
            type="password"
            dir="ltr"
            autoComplete="current-password"
            required
            value={current}
            onChange={(e) => setCurrent(e.target.value)}
          />
        </label>
        <label className={styles.field}>
          <span>{t('password.new')}</span>
          <input
            type="password"
            dir="ltr"
            autoComplete="new-password"
            required
            minLength={10}
            value={next}
            onChange={(e) => setNext(e.target.value)}
            aria-describedby="password-rules"
          />
        </label>
        <p id="password-rules" className="muted" style={{ fontSize: 13, margin: '-6px 0 14px' }}>
          {t('password.rules')}
        </p>
        <label className={styles.field}>
          <span>{t('password.confirm')}</span>
          <input
            type="password"
            dir="ltr"
            autoComplete="new-password"
            required
            value={confirm}
            onChange={(e) => setConfirm(e.target.value)}
          />
        </label>

        <button type="submit" className={styles.submit} disabled={saving}>
          {t('password.save')}
        </button>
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
      </form>
    </div>
  )
}
