import { useTranslation } from 'react-i18next'
import { useAgentReport } from '../../../agents/api'
import ReportView from '../../../agents/ReportView'
import QueryState from '../../../components/QueryState'

export default function ReportTab({ agentId }: { agentId: string }) {
  const { t } = useTranslation()
  const report = useAgentReport(agentId)
  return (
    <>
      <div className="pane-head">
        <p>{t('report.explainer')}</p>
      </div>
      <QueryState query={report}>{(data) => <ReportView report={data} />}</QueryState>
    </>
  )
}
