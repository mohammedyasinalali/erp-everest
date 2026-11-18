import { useTranslation } from 'react-i18next'
import { formatMoneyList, formatMonth } from '../lib/format'
import type { AgentReport } from './types'

/** Totals and monthly activity for one agent. Staff see it on the profile, agents in their portal. */
export default function ReportView({ report, you = false }: { report: AgentReport; you?: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const k = (key: string) => (you ? `report.you.${key}` : `report.${key}`)

  return (
    <>
      <div className="report-boxes">
        <div className="box">
          <div className="lbl">{t('report.confirmed')}</div>
          <div className="val">{report.confirmedInstallments}</div>
        </div>
        <div className="box">
          <div className="lbl">{t(k('totalCommissions'))}</div>
          <div className="val">{formatMoneyList(report.totalCommissions, lang)}</div>
        </div>
        <div className="box">
          <div className="lbl">{t(k('students'))}</div>
          <div className="val">{report.studentCount}</div>
        </div>
      </div>
      {report.months.length === 0 ? (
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
              {report.months.map((m) => (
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
  )
}
