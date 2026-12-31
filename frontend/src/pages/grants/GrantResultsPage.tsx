import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { useGrantResults } from '../../grants/api'
import { resultTone, type GrantAgeLine, type GrantResultLine } from '../../grants/types'
import { formatMoney, todayIso, type Currency } from '../../lib/format'
import { GrantTable, StockBoxes } from './GrantsPage'

const isDay = (s: string | null) => !!s && /^\d{4}-\d{2}-\d{2}$/.test(s)

/**
 * What selling grants gave (R06-04): price less capital and direct costs, by source, university and month, less the
 * capital of grants written off, plus what the company kept of what sales cancelled since had brought in. The unsold
 * stock is apart, at capital and market price, with its age and what's about to expire (R06-05): never part of realised
 * profit.
 */
export default function GrantResultsPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const today = todayIso()
  const to = isDay(params.get('to')) ? params.get('to')! : today
  const from = isDay(params.get('from')) ? params.get('from')! : `${to.slice(0, 4)}-01-01`
  const query = useGrantResults(from, to)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/grants">{t('grants.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('grants.results.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('grants.results.title')}</h1>
          <p>{t('grants.results.subtitle')}</p>
        </div>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.results.from')}</span>
          <input type="date" value={from} onChange={(e) => e.target.value && setParams({ from: e.target.value, to })} />
        </label>
        <label className="field">
          <span>{t('grants.results.to')}</span>
          <input type="date" value={to} onChange={(e) => e.target.value && setParams({ from, to: e.target.value })} />
        </label>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            <ResultCard title={t('grants.results.total')} lines={v.total} keyLabel={() => t('grants.results.all')} />
            <ResultCard title={t('grants.results.bySource')} lines={v.bySource} keyLabel={(k) => t(`grants.sources.${k}`)} />
            <ResultCard title={t('grants.results.byUniversity')} lines={v.byUniversity} keyLabel={(k) => k} />
            <ResultCard title={t('grants.results.byMonth')} lines={v.byMonth} keyLabel={(k) => k} />
            <section className="card" aria-labelledby="gr-stock">
              <h2 id="gr-stock">{t('grants.results.stock')}</h2>
              <StockBoxes stock={v.stock} />
              {v.stock.length === 0 && <p className="empty">{t('grants.none')}</p>}
              <p className="muted">{t('grants.results.stockNote')}</p>
              <Ages ages={v.ages} />
            </section>
            <section className="card" aria-labelledby="gr-soon">
              <h2 id="gr-soon">{t('grants.results.expiring')}</h2>
              {v.expiringSoon.length === 0 ? <p className="empty">{t('grants.results.noneExpiring')}</p> : <GrantTable rows={v.expiringSoon} />}
            </section>
          </>
        )}
      </QueryState>
    </>
  )
}

function ResultCard({ title, lines, keyLabel }: { title: string; lines: GrantResultLine[]; keyLabel: (key: string) => string }) {
  const { t, i18n } = useTranslation()
  const money = (amount: number, currency: Currency) => <bdi>{formatMoney({ amount, currency }, i18n.language)}</bdi>
  return (
    <section className="card">
      <h2>{title}</h2>
      {lines.length === 0 ? (
        <p className="empty">{t('grants.results.none')}</p>
      ) : (
        <div className="table-wrap">
          <table className="data">
            <thead>
              <tr>
                <th />
                <th>{t('grants.results.sales')}</th>
                <th>{t('grants.results.revenue')}</th>
                <th>{t('grants.fields.capital')}</th>
                <th>{t('grants.sell.directCosts')}</th>
                <th>{t('grants.result')}</th>
                <th>{t('grants.results.withdrawnLoss')}</th>
                <th>{t('grants.results.kept')}</th>
                <th>{t('grants.results.net')}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((l) => (
                <tr key={`${l.key}-${l.currency}`}>
                  <td>
                    {keyLabel(l.key)} <small className="muted">({l.currency})</small>
                  </td>
                  <td>{l.sales}</td>
                  <td>{money(l.revenue, l.currency)}</td>
                  <td>{money(l.capital, l.currency)}</td>
                  <td>{money(l.directCosts, l.currency)}</td>
                  <td className={tone(l.result)}>{money(l.result, l.currency)}</td>
                  <td>{l.withdrawn > 0 ? <>{money(l.withdrawnLoss, l.currency)} <small className="muted">×{l.withdrawn}</small></> : '—'}</td>
                  <td>{l.cancelled > 0 ? <>{money(l.kept, l.currency)} <small className="muted">×{l.cancelled}</small></> : '—'}</td>
                  <td className={tone(l.net)}>
                    <strong>{money(l.net, l.currency)}</strong>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

const tone = (value: number) => (resultTone(value) === 'neg' ? 'loss' : resultTone(value) === 'pos' ? 'gain' : undefined)

function Ages({ ages }: { ages: GrantAgeLine[] }) {
  const { t, i18n } = useTranslation()
  if (ages.length === 0) return null
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('grants.results.age')}</th>
            <th>{t('grants.results.count')}</th>
            <th>{t('grants.fields.capital')}</th>
          </tr>
        </thead>
        <tbody>
          {ages.map((a) => (
            <tr key={`${a.currency}-${a.bucket}`}>
              <td>
                <bdi>{t('grants.results.bucket', { range: a.bucket })}</bdi> <small className="muted">({a.currency})</small>
              </td>
              <td>{a.count}</td>
              <td>
                <bdi>{formatMoney({ amount: a.capital, currency: a.currency }, i18n.language)}</bdi>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
