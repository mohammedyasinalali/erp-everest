import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import QueryState from '../../components/QueryState'
import { formatDate } from '../../lib/format'
import { useDailyReports, useDeliverReport, useMakeReport } from '../../reports/api'

function formatDateTime(iso: string, lang: string): string {
  return new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))
}

/** The daily reports (R12-03): one per day, its delivery, and a retry that never sends twice. */
export default function DailyReportsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const manages = can(state.user, 'reports.manage')
  const query = useDailyReports()
  const make = useMakeReport()
  const deliver = useDeliverReport()

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/management">{t('reports.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('reports.daily.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('reports.daily.title')}</h1>
          <p>{t('reports.daily.subtitle')}</p>
        </div>
        {manages && (
          <button type="button" className="btn primary" disabled={make.isPending} onClick={() => make.mutate()}>
            {t('reports.daily.make')}
          </button>
        )}
      </div>
      <p className="notice">{t('reports.daily.whatsapp')}</p>
      <section className="card">
        <QueryState query={query}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('reports.daily.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('reports.daily.date')}</th>
                      <th className="hide-sm">{t('reports.daily.made')}</th>
                      <th>{t('reports.daily.delivery')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((r) => (
                      <tr key={r.id}>
                        <td>
                          <Link to={`/reports/${r.date}`}>{formatDate(r.date, lang, { withYear: true })}</Link>
                        </td>
                        <td className="hide-sm">
                          {formatDateTime(r.generatedAt, lang)} · {t(`reports.daily.trigger.${r.trigger}`)}
                        </td>
                        <td>
                          {r.deliveredAt ? (
                            <span className="pill ok">{t('reports.daily.delivered')}</span>
                          ) : (
                            <>
                              <span className="pill warn">{t('reports.daily.failed', { count: r.deliveryAttempts })}</span>
                              {r.deliveryError && (
                                <div>
                                  <small className="danger-text">{r.deliveryError}</small>
                                </div>
                              )}
                              {manages && (
                                <button
                                  type="button"
                                  className="btn sm"
                                  disabled={deliver.isPending}
                                  onClick={() => deliver.mutate(r.date)}
                                >
                                  {t('reports.daily.retry')}
                                </button>
                              )}
                            </>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>
    </>
  )
}
