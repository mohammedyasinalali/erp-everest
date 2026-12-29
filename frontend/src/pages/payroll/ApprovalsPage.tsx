import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { formatDate, formatMoney, formatMonth } from '../../lib/format'
import { usePayrollApprovals } from '../../payroll/api'
import type { ApprovalsView } from '../../payroll/types'
import Decide from './Decide'
import { ShareTerms, ShareWorking } from './ShareNotes'

/** Everything with a financial effect on pay that waits for the CEO: contracts, the month's items and adjustments. */
export default function ApprovalsPage() {
  const { t } = useTranslation()
  const query = usePayrollApprovals()
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/payroll">{t('payroll.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('payroll.approvalsTitle')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('payroll.approvalsTitle')}</h1>
          <p>{t('payroll.approvalsHint')}</p>
        </div>
      </div>
      <QueryState query={query}>{(view) => <Pending view={view} />}</QueryState>
    </>
  )
}

function Pending({ view }: { view: ApprovalsView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const month = (iso: string) => {
    const [y, m] = iso.split('-').map(Number)
    return formatMonth(y, m, lang)
  }
  if (view.contracts.length + view.items.length + view.adjustments.length === 0) {
    return <p className="empty card">{t('payroll.nothingPending')}</p>
  }

  return (
    <>
      {view.contracts.length > 0 && (
        <section className="card" aria-labelledby="pa-contracts">
          <h2 id="pa-contracts">{t('payroll.contracts.versions')}</h2>
          <ul className="list">
            {view.contracts.map(({ employeeId, employee, contract: c }) => (
              <li key={c.id} className="toolbar">
                <div>
                  <Link to={`/payroll/employees/${employeeId}`}>{employee}</Link>
                  <div>
                    <small className="muted">
                      {t('payroll.contracts.summary', {
                        money: formatMoney({ amount: c.monthlyAmount, currency: c.currency }, lang),
                        date: formatDate(c.effectiveFrom, lang, { withYear: true }),
                        count: c.payDelayDays,
                      })}
                      {c.createdBy && ` · ${c.createdBy}`}
                    </small>
                  </div>
                  <ShareTerms contract={c} />
                </div>
                {c.canDecide && <Decide what="contracts" id={c.id} label={employee} />}
              </li>
            ))}
          </ul>
        </section>
      )}
      {view.items.length > 0 && (
        <section className="card" aria-labelledby="pa-items">
          <h2 id="pa-items">{t('payroll.items.title')}</h2>
          <ul className="list">
            {view.items.map((i) => (
              <li key={i.id} className="toolbar">
                <div>
                  <Link to={`/payroll?month=${i.month.slice(0, 7)}`}>{i.employee}</Link>
                  <div>
                    <small className="muted">
                      {t(`payroll.itemKinds.${i.kind}`)} · {formatMoney({ amount: i.amount, currency: i.currency }, lang)} · {month(i.month)} · {i.note}
                    </small>
                  </div>
                  {i.calculation && <ShareWorking calculation={i.calculation} currency={i.currency} />}
                </div>
                {i.canDecide && <Decide what="items" id={i.id} label={`${i.employee} · ${t(`payroll.itemKinds.${i.kind}`)}`} />}
              </li>
            ))}
          </ul>
        </section>
      )}
      {view.adjustments.length > 0 && (
        <section className="card" aria-labelledby="pa-adjustments">
          <h2 id="pa-adjustments">{t('payroll.adjustments.title')}</h2>
          <ul className="list">
            {view.adjustments.map((a) => (
              <li key={a.id} className="toolbar">
                <div>
                  <Link to={`/payroll/payslips/${a.payslipId}`}>{a.employee}</Link>
                  <div>
                    <small className="muted">
                      {a.amount > 0 ? t('payroll.adjustments.more') : t('payroll.adjustments.less')} ·{' '}
                      {formatMoney({ amount: Math.abs(a.amount), currency: a.currency }, lang)} · {month(a.month)} · {a.reason}
                    </small>
                  </div>
                </div>
                {a.canDecide && <Decide what="adjustments" id={a.id} label={`${a.employee} · ${a.reason}`} />}
              </li>
            ))}
          </ul>
        </section>
      )}
    </>
  )
}
