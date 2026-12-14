import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { formatDate, formatMoney, formatMoneyList } from '../../lib/format'
import { usePortalCommissions } from '../../portal/api'
import PortalPageHead from './PortalPageHead'

export default function PortalCommissionsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const commissions = usePortalCommissions()

  return (
    <>
      <PortalPageHead title={t('portal.nav.commissions')} subtitle={t('portal.commissions.subtitle')} />
      <QueryState query={commissions}>
        {(c) => (
          <>
            <div className="boxes three">
              <StatBox
                label={t('portal.commissions.due')}
                value={formatMoneyList(c.due, lang)}
                note={<span className="pill info">{t('portal.commissions.students', { count: c.dueCount })}</span>}
              />
              <StatBox
                label={t('portal.commissions.paid')}
                value={formatMoneyList(c.paidSinceStart, lang)}
                note={<span className="pill muted">{t('portal.commissions.sinceStart')}</span>}
              />
              <StatBox
                label={t('portal.commissions.last')}
                value={c.lastPaidOn ? formatMoneyList(c.lastPayment, lang) : '—'}
                note={
                  c.lastPaidOn && <span className="pill muted">{formatDate(c.lastPaidOn, lang, { withYear: true })}</span>
                }
              />
            </div>
            <section className="card">
              {c.rows.length === 0 ? (
                <p className="empty">{t('commissions.none')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('receipts.cols.student')}</th>
                        <th>{t('receipts.cols.university')}</th>
                        <th>{t('commissions.amount')}</th>
                        <th>{t('commissions.status')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {c.rows.map((row) => (
                        <tr key={row.id}>
                          <td>{row.studentName}</td>
                          <td>{row.universityName}</td>
                          <td>{formatMoney(row.amount, lang)}</td>
                          <td>
                            {row.status === 'Due' ? (
                              <span className="pill warn">{t('commissions.Due')}</span>
                            ) : row.status === 'AwaitingCertificate' ? (
                              <span className="pill muted">{t('commissions.AwaitingCertificate')}</span>
                            ) : (
                              <span className="pill ok">{t('portal.commissions.paidPill')}</span>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          </>
        )}
      </QueryState>
    </>
  )
}
