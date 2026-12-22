import { useState } from 'react'
import { Navigate, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { homeFor } from '../auth/types'
import Form, { FormAlert, type FormProblem } from '../components/Form'
import LanguageSwitcher from '../components/LanguageSwitcher'
import { api } from '../lib/api'
import { passwordProblems } from '../lib/password'
import { refused } from '../lib/refusal'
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
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [saving, setSaving] = useState(false)

  if (state.status === 'loading') return null
  if (state.status === 'anonymous') return <Navigate to="/login" replace />
  const forced = state.user.mustChangePassword
  const home = homeFor(state.user.role)

  const check = () => ({
    newPassword: passwordProblems(next).length > 0 ? t('password.rules') : next === current && t('password.same'),
    confirmPassword: next !== confirm && t('password.mismatch'),
  })

  async function onSubmit() {
    setSaving(true)
    setProblem(null)
    try {
      await api.post('/auth/change-password', { currentPassword: current, newPassword: next })
      passwordChanged()
      void navigate(home, { replace: true })
    } catch (err) {
      setProblem(refused(err, t, { currentPassword: t('password.wrongCurrent'), newPassword: t('password.rules') }))
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className={styles.page}>
      <div className={styles.lang}>
        <LanguageSwitcher />
      </div>
      <Form className={styles.card} onSubmit={() => void onSubmit()} check={check} problem={problem} ownAlert>
        <div className={styles.logo}>
          EVEREST <span>EDU</span>
        </div>
        <h1>{forced ? t('password.forcedTitle') : t('password.title')}</h1>
        <p className="muted">{forced ? t('password.forcedSubtitle', { name: state.user.fullName }) : t('password.subtitle')}</p>

        <FormAlert className={styles.error} />

        <label className={styles.field}>
          <span>{forced ? t('password.temporary') : t('password.current')}</span>
          <input
            name="currentPassword"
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
            name="newPassword"
            type="password"
            dir="ltr"
            autoComplete="new-password"
            required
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
            name="confirmPassword"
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
      </Form>
    </div>
  )
}
