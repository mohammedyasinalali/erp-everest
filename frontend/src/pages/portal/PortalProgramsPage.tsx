import { useTranslation } from 'react-i18next'
import ProgramsCatalog from '../../programs/ProgramsCatalog'
import PortalPageHead from './PortalPageHead'

/** University fees: agents filter the catalog and download it as a PDF with their own logo. */
export default function PortalProgramsPage() {
  const { t } = useTranslation()
  return (
    <>
      <PortalPageHead title={t('portal.nav.programs')} subtitle={t('programs.portalSubtitle')} />
      <ProgramsCatalog />
    </>
  )
}
