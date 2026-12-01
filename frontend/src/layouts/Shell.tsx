import type { ReactNode } from 'react'
import { NavLink, Outlet } from 'react-router'
import { useTranslation } from 'react-i18next'
import LanguageSwitcher from '../components/LanguageSwitcher'
import NotificationBell from '../components/NotificationBell'
import UserCard from '../components/UserCard'
import styles from './Shell.module.css'

export type NavItem = { to: string; key: string; end?: boolean; badge?: number; badgeLabel?: string }

export function NavGroup({ title, items }: { title?: string; items: NavItem[] }) {
  const { t } = useTranslation()
  return (
    <>
      {title && <div className={styles.group}>{title}</div>}
      {items.map((item) => (
        <NavLink
          key={item.to}
          to={item.to}
          end={item.end}
          className={({ isActive }) => (isActive ? `${styles.link} ${styles.active}` : styles.link)}
        >
          {t(item.key)}
          {!!item.badge && (
            <span className={styles.badge} aria-label={item.badgeLabel ?? t('portal.nav.badge', { count: item.badge })}>
              {item.badge}
            </span>
          )}
        </NavLink>
      ))}
    </>
  )
}

export function SoonItem({ labelKey }: { labelKey: string }) {
  const { t } = useTranslation()
  return (
    <span className={`${styles.link} ${styles.soon}`}>
      {t(labelKey)}
      <small>{t('common.soon')}</small>
    </span>
  )
}

export function NavHeading({ children }: { children: ReactNode }) {
  return <div className={styles.group}>{children}</div>
}

/** Sidebar + top bar + page content. Used by both the staff app and the agent portal. */
export default function Shell({
  tag,
  nav,
  search,
  userSubtitle,
}: {
  tag?: string
  nav: ReactNode
  /** Shown above the menu (the staff quick search). */
  search?: ReactNode
  userSubtitle?: string
}) {
  return (
    <div className={styles.shell}>
      <aside className={styles.side}>
        <div className={styles.top}>
          <div className={styles.logo}>
            EVEREST <span>EDU</span>
            {tag && <small className={styles.tag}>{tag}</small>}
          </div>
          <NotificationBell />
        </div>
        {search}
        <nav className={styles.scroll}>{nav}</nav>
        <UserCard subtitle={userSubtitle} />
      </aside>

      <div className={styles.main}>
        <header className={styles.topbar}>
          <LanguageSwitcher />
        </header>
        <main className={styles.content}>
          <Outlet />
        </main>
      </div>
    </div>
  )
}
