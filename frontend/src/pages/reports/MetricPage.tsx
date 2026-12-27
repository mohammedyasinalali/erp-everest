import { Link, useParams, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { marketName, useMarkets } from '../../agents/markets'
import QueryState from '../../components/QueryState'
import { formatDate, formatMoney, formatMoneyList } from '../../lib/format'
import { useDetails } from '../../reports/api'
import { metrics, noMarket, readFilter, type Metric, type PeriodFilter } from '../../reports/types'
import NotFoundPage from '../NotFoundPage'

const moneyMetrics: Metric[] = ['collections', 'profit', 'receivables', 'commitments', 'shares', 'payouts', 'netAssets', 'liquidity', 'aging']

/** As it stands now, whatever the period. */
const nowMetrics: Metric[] = ['receivables', 'commitments', 'shares', 'payouts', 'netAssets', 'liquidity', 'aging']

/** The whole company's, whatever the market. */
const companyMetrics: Metric[] = ['netAssets', 'liquidity', 'aging']

/** The rows behind one figure on the dashboard: with the same filters, they add up to it (R12-01). */
export default function MetricPage() {
  const { metric = '' } = useParams()
  const [params] = useSearchParams()
  if (!metrics.includes(metric as Metric)) return <NotFoundPage />
  return (
    <Details
      metric={metric as Metric}
      filter={readFilter(params)}
      back={params.toString()}
    />
  )
}

function Details({ metric, filter, back }: { metric: Metric; filter: PeriodFilter; back: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const query = useDetails(metric, filter)
  const withMoney = moneyMetrics.includes(metric)
  const byMarket = !companyMetrics.includes(metric) && filter.market
  const markets = useMarkets({ enabled: !!byMarket && byMarket !== noMarket })
  const market = markets.data?.find((m) => m.id === byMarket)
  const narrowed = [
    byMarket === noMarket ? t('reports.filters.noMarket') : market && marketName(market, lang),
    withMoney && filter.currency,
  ].filter(Boolean)
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to={`/management?${back}`}>{t('reports.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t(`reports.metrics.${metric}`)}</span>
      </nav>
      <QueryState query={query}>
        {(page) => (
          <>
            <div className="page-head">
              <div>
                <h1>{t(`reports.metrics.${metric}`)}</h1>
                <p>
                  {nowMetrics.includes(metric)
                    ? t('reports.details.now')
                    : t('reports.details.range', { from: formatDate(page.from, lang, { withYear: true }), to: formatDate(page.to, lang, { withYear: true }) })}
                  {narrowed.map((n) => ` · ${n}`)}
                </p>
              </div>
            </div>
            <section className="card">
              <p>
                <strong>{t('reports.details.count', { count: page.count })}</strong>
                {withMoney && ` · ${t('reports.details.total')}: ${formatMoneyList(page.sums, lang)}`}
              </p>
              {page.rows.length === 0 ? (
                <p className="empty">{t('reports.details.none')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <tbody>
                      {page.rows.map((r, i) => (
                        <tr key={`${r.link}-${i}`}>
                          <td>
                            <Link to={r.link}>{r.title}</Link>
                            {(r.subtitle || r.part) && (
                              <div>
                                <small className="muted">
                                  {[r.part && t(metric === 'aging' ? `reports.aging.groups.${r.part}` : `reports.netParts.${r.part}`), r.subtitle].filter(Boolean).join(' · ')}
                                </small>
                              </div>
                            )}
                          </td>
                          <td>{r.date ? formatDate(r.date, lang, { withYear: true }) : ''}</td>
                          {withMoney && <td>{r.amount ? formatMoney(r.amount, lang) : ''}</td>}
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              {page.count > page.rows.length && <p className="muted">{t('reports.details.more', { shown: page.rows.length, count: page.count })}</p>}
            </section>
          </>
        )}
      </QueryState>
    </>
  )
}
