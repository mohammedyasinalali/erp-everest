import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import styles from './UserCard.module.css'

/** Signed-in user's name, role and a sign-out button, at the bottom of the sidebar. */
export default function UserCard({ subtitle }: { subtitle?: string }) {
  const { t } = useTranslation()
  const { state, logout } = useAuth()
  if (state.status !== 'authenticated') return null
  const { user } = state

  return (
    <div className={styles.me}>
      <span className={styles.avatar} aria-hidden="true">
        {user.fullName.trim().charAt(0)}
      </span>
      <div className={styles.who}>
        <b>{user.fullName}</b>
        <small>{subtitle ?? t(`roles.${user.role}`)}</small>
        <Link to="/change-password" className={styles.pw}>
          {t('password.title')}
        </Link>
      </div>
      <button type="button" className={styles.logout} onClick={() => void logout()}>
        {t('auth.logout')}
      </button>
    </div>
  )
}
