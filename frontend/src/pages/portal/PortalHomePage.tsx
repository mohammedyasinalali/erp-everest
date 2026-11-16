import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'

export default function PortalHomePage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const firstName = state.user?.fullName.split(' ')[0] ?? ''
  return (
    <>
      <h1>{t('portal.home.greeting', { name: firstName })}</h1>
      <p className="muted">{t('portal.home.subtitle')}</p>
    </>
  )
}
