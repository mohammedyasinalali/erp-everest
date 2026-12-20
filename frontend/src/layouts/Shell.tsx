import { useId, useState, type ReactNode } from 'react'
import { NavLink, Outlet, useLocation } from 'react-router'
import { useTranslation } from 'react-i18next'
import Icon from '../components/Icon'
import LanguageSwitcher from '../components/LanguageSwitcher'
import NotificationBell from '../components/NotificationBell'
import UserCard from '../components/UserCard'
import CompanyLogo from '../components/CompanyLogo'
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
  const { t } = useTranslation()
  const drawerId = useId()
  // On phones the menu folds away behind a button (CSS only shows the button there); desktop is unchanged.
  const [menuOpen, setMenuOpen] = useState(false)
  const { pathname } = useLocation()
  const [seenPath, setSeenPath] = useState(pathname)
  if (pathname !== seenPath) {
    // Picking a page folds the menu back so the page is what's on screen.
    setSeenPath(pathname)
    setMenuOpen(false)
  }

  return (
    <div className={styles.shell}>
      <aside className={styles.side}>
        <div className={styles.top}>
          <div className={styles.logo}>
            <CompanyLogo className={styles.brand} imageClassName={styles.brandImage} />
            {tag && <small className={styles.tag}>{tag}</small>}
          </div>
          <div className={styles.topActions}>
            <NotificationBell />
            <button
              type="button"
              className={styles.menuButton}
              aria-label={t('nav.menu')}
              aria-expanded={menuOpen}
              aria-controls={drawerId}
              onClick={() => setMenuOpen((o) => !o)}
            >
              <Icon name={menuOpen ? 'close' : 'menu'} size={22} />
            </button>
          </div>
        </div>
        <div id={drawerId} className={menuOpen ? `${styles.drawer} ${styles.drawerOpen}` : styles.drawer}>
          {search}
          <nav className={styles.scroll}>{nav}</nav>
          <UserCard subtitle={userSubtitle} />
        </div>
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
