import { useTranslation } from 'react-i18next'
import { useAgentReport } from '../../../agents/api'
import QueryState from '../../../components/QueryState'
import { formatMoneyList, formatMonth } from '../../../lib/format'

export default function ReportTab({ agentId }: { agentId: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const report = useAgentReport(agentId)

  return (
    <>
      <div className="pane-head">
        <p>{t('report.explainer')}</p>
      </div>
      <QueryState query={report}>
        {(data) => (
          <>
            <div className="report-boxes">
              <div className="box">
                <div className="lbl">{t('report.confirmed')}</div>
                <div className="val">{data.confirmedInstallments}</div>
              </div>
              <div className="box">
                <div className="lbl">{t('report.totalCommissions')}</div>
                <div className="val">{formatMoneyList(data.totalCommissions, lang)}</div>
              </div>
              <div className="box">
                <div className="lbl">{t('report.students')}</div>
                <div className="val">{data.studentCount}</div>
              </div>
            </div>
            {data.months.length === 0 ? (
              <p className="empty">{t('report.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('report.month')}</th>
                      <th>{t('report.newStudents')}</th>
                      <th>{t('report.receipts')}</th>
                      <th>{t('report.commissions')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.months.map((m) => (
                      <tr key={`${m.year}-${m.month}`}>
                        <td>{formatMonth(m.year, m.month, lang)}</td>
                        <td>{m.newStudents}</td>
                        <td>{m.receiptsUploaded}</td>
                        <td>{formatMoneyList(m.commissions, lang)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </QueryState>
    </>
  )
}
