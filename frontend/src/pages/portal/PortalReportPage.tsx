import { useTranslation } from 'react-i18next'
import ReportView from '../../agents/ReportView'
import QueryState from '../../components/QueryState'
import { usePortalReport } from '../../portal/api'
import PortalPageHead from './PortalPageHead'

export default function PortalReportPage() {
  const { t } = useTranslation()
  const report = usePortalReport()
  return (
    <>
      <PortalPageHead title={t('portal.nav.report')} subtitle={t('portal.report.subtitle')} />
      <section className="card">
        <QueryState query={report}>{(data) => <ReportView report={data} you />}</QueryState>
      </section>
    </>
  )
}
