import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { currencies, formatDate, formatMoney, type Currency } from '../../lib/format'
import { useAllocation } from '../../treasury/api'

/**
 * A period's spending spread over its registrations (R08-02): a student's service once, on that registration; a
 * department's by its rule; the general over all. What has no rule yet is shown apart, and the shares always add back
 * to what was spent.
 */
export default function AllocationPage() {
  const { t, i18n } = useTranslation()
  const [from, setFrom] = useState(() => new Date().toISOString().slice(0, 7))
  const [to, setTo] = useState(from)
  const [currency, setCurrency] = useState<Currency>('USD')
  const query = useAllocation(`${from}-01`, `${(to < from ? from : to)}-01`, currency)
  const money = (amount: number) => formatMoney({ amount, currency }, i18n.language)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/treasury">{t('treasury.title')}</Link>
        <span aria-hidden="true">›</span>
        <Link to="/treasury/budgets">{t('budgets.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('budgets.allocation.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('budgets.allocation.title')}</h1>
          <p>{t('budgets.allocation.subtitle')}</p>
        </div>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('budgets.allocation.from')}</span>
          <input type="month" value={from} onChange={(e) => e.target.value && setFrom(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('budgets.allocation.to')}</span>
          <input type="month" value={to} min={from} onChange={(e) => e.target.value && setTo(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            <div className="boxes">
              <StatBox label={t('budgets.allocation.total')} value={money(v.total)} />
              <StatBox label={t('budgets.allocation.direct')} value={money(v.direct)} />
              <StatBox label={t('budgets.allocation.spread')} value={money(v.spread)} />
              <StatBox
                label={t('budgets.allocation.unallocated')}
                value={money(v.unallocated)}
                alert={v.unallocated !== 0}
                note={v.unallocated !== 0 ? <small className="muted">{t('budgets.allocation.unallocatedNote')}</small> : undefined}
              />
            </div>
            {!v.balanced && (
              <p className="notice" role="alert">
                {t('budgets.allocation.unbalanced')}
              </p>
            )}
            <section className="card" aria-labelledby="a-centres">
              <h2 id="a-centres">{t('budgets.allocation.byCentre')}</h2>
              {v.centres.length === 0 ? (
                <p className="empty">{t('budgets.allocation.nothing')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('budgets.columns.centre')}</th>
                        <th>{t('budgets.costCentres.rule')}</th>
                        <th>{t('budgets.allocation.total')}</th>
                        <th>{t('budgets.allocation.direct')}</th>
                        <th>{t('budgets.allocation.spread')}</th>
                        <th>{t('budgets.allocation.unallocated')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {v.centres.map((c) => (
                        <tr key={c.costCentreId}>
                          <td>
                            <strong>{c.code}</strong> · {c.name}
                          </td>
                          <td>
                            {t(`budgets.bases.${c.allocationBase}`)}
                            {c.registrations > 0 && (
                              <small className="muted"> · {t('budgets.allocation.over', { count: c.registrations })}</small>
                            )}
                          </td>
                          <td>{money(c.total)}</td>
                          <td>{money(c.direct)}</td>
                          <td>{money(c.spread)}</td>
                          <td>{c.unallocated !== 0 ? <span className="pill warn">{money(c.unallocated)}</span> : money(0)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
            <section className="card" aria-labelledby="a-regs">
              <h2 id="a-regs">{t('budgets.allocation.byRegistration')}</h2>
              {v.registrations.length === 0 ? (
                <p className="empty">{t('budgets.allocation.noRegistrations')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('budgets.allocation.student')}</th>
                        <th>{t('budgets.allocation.registeredOn')}</th>
                        <th>{t('budgets.allocation.channel')}</th>
                        <th>{t('budgets.allocation.direct')}</th>
                        <th>{t('budgets.allocation.departments')}</th>
                        <th>{t('budgets.allocation.general')}</th>
                        <th>{t('budgets.allocation.total')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {v.registrations.map((r) => (
                        <tr key={r.enrollmentId}>
                          <td>
                            {r.student} <small className="muted">· {r.university}</small>
                            {r.application && (
                              <small className="muted" dir="ltr">
                                {' '}
                                {r.application}
                              </small>
                            )}
                          </td>
                          <td>{formatDate(r.enrolledOn, i18n.language)}</td>
                          <td>{r.viaAgent ? t('budgets.allocation.viaAgent') : t('budgets.allocation.directChannel')}</td>
                          <td>{money(r.direct)}</td>
                          <td>{money(r.departments)}</td>
                          <td>{money(r.general)}</td>
                          <td>
                            <strong>{money(r.total)}</strong>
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
