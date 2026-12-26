import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { useClaims, type ClaimFilter } from '../../commissions/api'
import { formatDate, formatMoney } from '../../lib/format'

const states: ClaimFilter['state'][] = ['open', 'decided', 'all']

/** Every review claim (R05-04), those waiting first: for the deputy and the CEO. */
export default function ClaimsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [filter, setFilter] = useState<ClaimFilter>({ state: 'open', search: '', page: 1 })
  const query = useClaims(filter)
  const sum = (key: 'losses' | 'toRecover' | 'recovered') =>
    query.data?.totals.map((x) => formatMoney({ amount: x[key], currency: x.currency }, lang)).join(' · ') || '—'

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/commissions">{t('partnerCommissions.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('partnerCommissions.log.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('partnerCommissions.log.title')}</h1>
          <p>{t('partnerCommissions.log.subtitle')}</p>
        </div>
      </div>

      {query.data && (
        <div className="boxes">
          <StatBox alert={query.data.open > 0} label={t('partnerCommissions.log.waiting')} value={query.data.open} />
          <StatBox label={t('partnerCommissions.log.losses')} value={sum('losses')} />
          <StatBox label={t('partnerCommissions.log.toRecover')} value={sum('toRecover')} />
          <StatBox label={t('partnerCommissions.log.recovered')} value={sum('recovered')} />
        </div>
      )}

      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('partnerCommissions.log.searchHint')}
            aria-label={t('partnerCommissions.log.searchHint')}
            value={filter.search}
            onChange={(e) => setFilter({ ...filter, search: e.target.value, page: 1 })}
          />
          <select
            aria-label={t('partnerCommissions.filter')}
            value={filter.state}
            onChange={(e) => setFilter({ ...filter, state: e.target.value as ClaimFilter['state'], page: 1 })}
          >
            {states.map((s) => (
              <option key={s} value={s}>
                {t(`partnerCommissions.log.states.${s}`)}
              </option>
            ))}
          </select>
        </div>
        <QueryState query={query}>
          {(data) =>
            data.items.length === 0 ? (
              <p className="empty">{t('partnerCommissions.log.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('partnerCommissions.cols.application')}</th>
                      <th className="hide-sm">{t('partnerCommissions.cols.partner')}</th>
                      <th>{t('partnerCommissions.claims.reason')}</th>
                      <th>{t('partnerCommissions.claims.decision')}</th>
                      <th className="hide-sm">{t('partnerCommissions.claims.loss')}</th>
                      <th className="hide-sm">{t('partnerCommissions.claims.recovery')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.items.map(({ claim: x, ...row }) => {
                      const money = (amount: number) => <bdi>{formatMoney({ amount, currency: row.currency }, lang)}</bdi>
                      return (
                        <tr key={x.id}>
                          <td>
                            <Link to={`/commissions/${row.commissionId}`} dir="ltr" style={{ whiteSpace: 'nowrap' }}>
                              {row.applicationCode}
                            </Link>
                            <div>
                              <small className="muted">
                                <bdi>{row.student.name}</bdi>
                              </small>
                            </div>
                          </td>
                          <td className="hide-sm" dir="auto">
                            {row.partner}
                          </td>
                          <td>
                            {t(`partnerCommissions.claims.reasons.${x.reason}`)}
                            <div>
                              <small className="muted">
                                <bdi>{x.details}</bdi>
                              </small>
                            </div>
                            <small className="muted">
                              {x.openedBy ?? t('partnerCommissions.claims.system')} · {formatDate(x.openedAt, lang, { withYear: true })}
                              {x.files.length > 0 && ` · ${t('partnerCommissions.log.files', { count: x.files.length })}`}
                            </small>
                          </td>
                          <td>
                            {x.decision === null ? (
                              <span className="pill rejected">{t('partnerCommissions.claims.pending')}</span>
                            ) : (
                              <>
                                {t(`partnerCommissions.claims.decisions.${x.decision}`)}
                                <div>
                                  <small className="muted">
                                    <bdi>{x.decisionNote}</bdi>
                                  </small>
                                </div>
                                <small className="muted">
                                  {x.decidedBy}
                                  {x.decidedAt && ` · ${formatDate(x.decidedAt, lang, { withYear: true })}`}
                                </small>
                              </>
                            )}
                          </td>
                          <td className="hide-sm">{x.approvedLoss === null ? '—' : money(x.approvedLoss)}</td>
                          <td className="hide-sm">
                            {x.recovery ? (
                              <>
                                {money(x.recovery.recovered)} {t('partnerCommissions.claims.outOf')} {money(x.recovery.amount)}
                              </>
                            ) : (
                              '—'
                            )}
                          </td>
                        </tr>
                      )
                    })}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
        {(filter.page > 1 || query.data?.hasMore) && (
          <div className="pager">
            <button type="button" className="btn sm" disabled={filter.page === 1} onClick={() => setFilter({ ...filter, page: filter.page - 1 })}>
              {t('programs.previous')}
            </button>
            <button type="button" className="btn sm" disabled={!query.data?.hasMore} onClick={() => setFilter({ ...filter, page: filter.page + 1 })}>
              {t('programs.next')}
            </button>
          </div>
        )}
      </section>
    </>
  )
}
