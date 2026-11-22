import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import Shell, { NavGroup, NavHeading, SoonItem } from './Shell'

const workLinks = [
  { to: '/', key: 'nav.home', end: true },
  { to: '/tasks', key: 'nav.tasks' },
  { to: '/my-leave', key: 'nav.myLeave' },
]

const comingSoon = ['nav.finance', 'nav.admissions', 'nav.sales', 'nav.marketing', 'nav.it']

/** Shell for company users (Admin and Staff). */
export default function AppLayout() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const isAdmin = state.user?.role === 'Admin'

  // HR records are admin-only; staff manage their own leave from "my leave".
  const managementLinks = [
    { to: '/students', key: 'nav.students' },
    { to: '/programs', key: 'nav.programs' },
    { to: '/agents', key: 'nav.agents' },
    ...(isAdmin ? [{ to: '/employees', key: 'nav.employees' }] : []),
    { to: '/documents', key: 'nav.documents' },
  ]

  const systemLinks = [
    ...(isAdmin ? [{ to: '/users', key: 'nav.users' }] : []),
    { to: '/settings', key: 'nav.settings' },
  ]

  return (
    <Shell
      nav={
        <>
          <NavGroup title={t('nav.work')} items={workLinks} />
          <NavGroup title={t('nav.management')} items={managementLinks} />
          <NavHeading>{t('nav.comingSoon')}</NavHeading>
          {comingSoon.map((key) => (
            <SoonItem key={key} labelKey={key} />
          ))}
          <NavGroup title={t('nav.system')} items={systemLinks} />
        </>
      }
    />
  )
}
