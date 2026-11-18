import { NavLink, Outlet } from 'react-router'
import { useTranslation } from 'react-i18next'
import { languages } from '../i18n'
import styles from './AppLayout.module.css'

const workLinks = [
  { to: '/', key: 'nav.home', end: true },
  { to: '/tasks', key: 'nav.tasks' },
]

const managementLinks = [
  { to: '/agents', key: 'nav.agents' },
  { to: '/employees', key: 'nav.employees' },
  { to: '/documents', key: 'nav.documents' },
]

const comingSoon = ['nav.finance', 'nav.admissions', 'nav.sales', 'nav.marketing', 'nav.it']

const systemLinks = [{ to: '/settings', key: 'nav.settings' }]

type NavItem = { to: string; key: string; end?: boolean }

function NavGroup({ title, items }: { title: string; items: NavItem[] }) {
  const { t } = useTranslation()
  return (
    <>
      <div className={styles.group}>{title}</div>
      {items.map((item) => (
        <NavLink
          key={item.to}
          to={item.to}
          end={item.end}
          className={({ isActive }) => (isActive ? `${styles.link} ${styles.active}` : styles.link)}
        >
          {t(item.key)}
        </NavLink>
      ))}
    </>
  )
}

export default function AppLayout() {
  const { t, i18n } = useTranslation()

  return (
    <div className={styles.shell}>
      <aside className={styles.side}>
        <div className={styles.logo}>
          EVEREST <span>EDU</span>
        </div>
        <nav className={styles.scroll}>
          <NavGroup title={t('nav.work')} items={workLinks} />
          <NavGroup title={t('nav.management')} items={managementLinks} />
          <div className={styles.group}>{t('nav.comingSoon')}</div>
          {comingSoon.map((key) => (
            <span key={key} className={`${styles.link} ${styles.soon}`}>
              {t(key)}
              <small>{t('common.soon')}</small>
            </span>
          ))}
          <NavGroup title={t('nav.system')} items={systemLinks} />
        </nav>
      </aside>

      <div className={styles.main}>
        <header className={styles.topbar}>
          <div className={styles.seg} role="group" aria-label="Language">
            {languages.map((lang) => (
              <button
                key={lang.code}
                type="button"
                aria-pressed={i18n.language === lang.code}
                onClick={() => void i18n.changeLanguage(lang.code)}
              >
                {lang.label}
              </button>
            ))}
          </div>
        </header>
        <main className={styles.content}>
          <Outlet />
        </main>
      </div>
    </div>
  )
}
