import { useTranslation } from 'react-i18next'
import Shell, { NavGroup } from './Shell'

const portalLinks = [
  { to: '/portal', key: 'portal.nav.home', end: true },
  { to: '/portal/installments', key: 'portal.nav.installments' },
  { to: '/portal/documents', key: 'portal.nav.documents' },
  { to: '/portal/commissions', key: 'portal.nav.commissions' },
  { to: '/portal/report', key: 'portal.nav.report' },
]

/** Shell for agents: they only see their own students, installments and commissions. */
export default function PortalLayout() {
  const { t } = useTranslation()
  return <Shell tag={t('portal.title')} nav={<NavGroup items={portalLinks} />} userSubtitle={t('roles.Agent')} />
}
