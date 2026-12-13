import { useTranslation } from 'react-i18next'
import { usePortalSummary } from '../portal/api'
import Shell, { NavGroup } from './Shell'

/** Shell for agents: they only see their own students, installments and commissions. */
export default function PortalLayout() {
  const { t } = useTranslation()
  const summary = usePortalSummary()

  const links = [
    { to: '/portal', key: 'portal.nav.home', end: true },
    { to: '/portal/students', key: 'portal.nav.students' },
    { to: '/portal/programs', key: 'portal.nav.programs' },
    { to: '/portal/installments', key: 'portal.nav.installments', badge: summary.data?.missingReceipts },
    { to: '/portal/documents', key: 'portal.nav.documents' },
    { to: '/portal/commissions', key: 'portal.nav.commissions' },
    { to: '/portal/report', key: 'portal.nav.report' },
  ]

  const subtitle = summary.data ? `${t('roles.Agent')} · ${summary.data.city}` : t('roles.Agent')
  return <Shell tag={t('portal.title')} nav={<NavGroup items={links} />} userSubtitle={subtitle} />
}
