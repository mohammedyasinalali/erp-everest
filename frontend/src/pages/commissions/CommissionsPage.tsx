import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import QueryState from '../../components/QueryState'
import { useCommissions, type CommissionFilter } from '../../commissions/api'
import { commissionPill, commissionStatuses, type CommissionStatus, type CommissionTotal } from '../../commissions/types'
import { formatDate, formatMoney } from '../../lib/format'


/** What is still in play, in the order it moves: settled statuses are left out of the summary. */
const summaryStatuses: CommissionStatus[] = ['Expected', 'Conditional', 'Met', 'Confirmed', 'Invoiced', 'PartlyCollected', 'UnderReview']

function Summary({ totals }: { totals: CommissionTotal[] }) {
  const { t, i18n } = useTranslation()
  const shown = summaryStatuses
    .map((status) => ({ status, lines: totals.filter((x) => x.status === status) }))
    .filter((s) => s.lines.length > 0)
  if (shown.length === 0) return null
  return (
    <dl className="app-facts card" aria-label={t('partnerCommissions.summary')}>
      {shown.map(({ status, lines }) => (
        <div key={status}>
          <dt>{t(`partnerCommissions.status.${status}`)}</dt>
          <dd>
            {lines.map((l) => (
              <div key={l.currency}>
                <bdi>{formatMoney({ amount: l.amount, currency: l.currency }, i18n.language)}</bdi>{' '}
                <small className="muted">({l.count})</small>
              </div>
            ))}
          </dd>
        </div>
      ))}
    </dl>
  )
}

export default function CommissionsPage() {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const lang = i18n.language
  // The management dashboard links straight to a status (e.g. ?status=Met).
  const [params] = useSearchParams()
  const linked = params.get('status') as CommissionStatus | null
  const [filter, setFilter] = useState<CommissionFilter>({
    status: linked && commissionStatuses.includes(linked) ? linked : 'open',
    search: '',
    page: 1,
  })
  const query = useCommissions(filter)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('partnerCommissions.title')}</h1>
          <p>{t('partnerCommissions.subtitle')}</p>
        </div>
        {can(state.user, 'commissions.review') && (
          <div className="actions">
            <Link to="/commissions/claims" className="btn">
              {t('partnerCommissions.log.title')}
            </Link>
          </div>
        )}
      </div>

      {query.data && <Summary totals={query.data.totals} />}

      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('partnerCommissions.searchHint')}
            aria-label={t('partnerCommissions.searchHint')}
            value={filter.search}
            onChange={(e) => setFilter({ ...filter, search: e.target.value, page: 1 })}
          />
          <select
            aria-label={t('partnerCommissions.filter')}
            value={filter.status}
            onChange={(e) => setFilter({ ...filter, status: e.target.value as CommissionFilter['status'], page: 1 })}
          >
            <option value="open">{t('partnerCommissions.open')}</option>
            {commissionStatuses.map((s) => (
              <option key={s} value={s}>
                {t(`partnerCommissions.status.${s}`)}
              </option>
            ))}
            <option value="all">{t('partnerCommissions.everything')}</option>
          </select>
        </div>
        <QueryState query={query}>
          {(data) =>
            data.items.length === 0 ? (
              <p className="empty">{t('partnerCommissions.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('partnerCommissions.cols.application')}</th>
                      <th className="hide-sm">{t('partnerCommissions.cols.partner')}</th>
                      <th>{t('partnerCommissions.cols.status')}</th>
                      <th>{t('partnerCommissions.cols.entitlement')}</th>
                      <th>{t('partnerCommissions.cols.outstanding')}</th>
                      <th className="hide-sm">{t('partnerCommissions.cols.expectedOn')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.items.map((c) => (
                      <tr key={c.id}>
                        <td>
                          <Link to={`/commissions/${c.id}`} dir="ltr" style={{ whiteSpace: 'nowrap' }}>
                            {c.applicationCode}
                          </Link>
                          <div>
                            <small className="muted" dir="auto">
                              {c.student.name}
                            </small>
                          </div>
                        </td>
                        <td className="hide-sm" dir="auto">
                          {c.partner} <small className="muted">· {t('partners.version', { version: c.version })}</small>
                        </td>
                        <td>
                          <span className={`pill ${commissionPill[c.status]}`}>{t(`partnerCommissions.status.${c.status}`)}</span>
                          {c.reducedOn && (
                            <div>
                              <small className="muted">{t('partnerCommissions.reducedOn', { date: formatDate(c.reducedOn, lang) })}</small>
                            </div>
                          )}
                        </td>
                        <td>
                          <bdi>{formatMoney(c.entitlement, lang)}</bdi>
                        </td>
                        <td>
                          <bdi>{formatMoney(c.outstanding, lang)}</bdi>
                        </td>
                        <td className="hide-sm">{c.expectedOn ? formatDate(c.expectedOn, lang, { withYear: true }) : '—'}</td>
                      </tr>
                    ))}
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
