import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, formatMonth, parseAmount } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useAdjust, usePayslip } from '../../payroll/api'
import type { PayLine, PayslipView } from '../../payroll/types'
import NotFoundPage from '../NotFoundPage'
import Decide, { ApprovalPill } from './Decide'

/**
 * One employee's payslip for a month (R09-05), printable. It never changes once the month closed: a correction is an
 * adjustment linked to it (R09-03). Only the employee it belongs to, the deputy and the CEO can open it.
 */
export default function PayslipPage() {
  const { id = '' } = useParams()
  const query = usePayslip(id)
  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />
  return <QueryState query={query}>{(view) => <Payslip view={view} />}</QueryState>
}

function Payslip({ view }: { view: PayslipView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const manage = can(state.user, 'payroll.manage')
  const approve = can(state.user, 'payroll.approve')
  const money = (amount: number) => formatMoney({ amount: Math.abs(amount), currency: view.currency }, lang)
  const [y, m] = view.month.split('-').map(Number)
  const month = formatMonth(y, m, lang)
  const [adjusting, setAdjusting] = useState(false)

  return (
    <>
      <nav className="crumbs no-print" aria-label={t('common.breadcrumb')}>
        {manage ? (
          <Link to={`/payroll?month=${view.month.slice(0, 7)}`}>{t('payroll.title')}</Link>
        ) : (
          <Link to="/payroll/mine">{t('payroll.mine.title')}</Link>
        )}
        <span aria-hidden="true">›</span>
        <span>{view.employee}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('payroll.payslipTitle', { month })}</h1>
          <p>
            {view.employee} · {view.jobTitle} · {t(`departments.${view.department}`)}
          </p>
        </div>
        <div className="actions no-print">
          {manage && (
            <button type="button" className="btn" onClick={() => setAdjusting(true)}>
              {t('payroll.adjustments.add')}
            </button>
          )}
          <button type="button" className="btn primary" onClick={() => window.print()}>
            {t('payroll.print')}
          </button>
        </div>
      </div>

      <section className="card" aria-labelledby="ps-lines">
        <h2 id="ps-lines">{t('payroll.lines')}</h2>
        <div className="table-wrap">
          <table className="data">
            <tbody>
              {view.lines.map((l, i) => (
                <tr key={l.itemId ?? `${l.kind}-${i}`}>
                  <td>
                    <strong>{t(`payroll.lineKinds.${l.kind}`)}</strong>
                    <div>
                      <small className="muted">{describe(t, l, lang, view.currency, view.daysInMonth)}</small>
                    </div>
                  </td>
                  <td dir="ltr">
                    {l.amount < 0 ? '−' : ''}
                    {money(l.amount)}
                  </td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th>{t('payroll.gross')}</th>
                <td dir="ltr">{money(view.gross)}</td>
              </tr>
              {view.deductions > 0 && (
                <tr>
                  <th>{t('payroll.deductions')}</th>
                  <td dir="ltr">−{money(view.deductions)}</td>
                </tr>
              )}
              <tr>
                <th>{t('payroll.net')}</th>
                <td dir="ltr">
                  <strong>{money(view.net)}</strong>
                </td>
              </tr>
            </tfoot>
          </table>
        </div>
        <p className="muted">
          {t('payroll.daysOf', { paid: view.paidDays, days: view.daysInMonth })} · {t('payroll.due', { date: formatDate(view.dueOn, lang, { withYear: true }) })}
        </p>
      </section>

      <div className="boxes">
        <StatBox label={t('payroll.paid')} value={money(view.paid)} />
        <StatBox label={view.left >= 0 ? t('payroll.left') : t('payroll.leftOwed')} value={money(view.left)} />
      </div>

      {view.adjustments.length > 0 && (
        <section className="card" aria-labelledby="ps-adjustments">
          <h2 id="ps-adjustments">{t('payroll.adjustments.title')}</h2>
          <p className="muted">{t('payroll.adjustments.hint')}</p>
          <div className="table-wrap">
            <table className="data">
              <tbody>
                {view.adjustments.map((a) => (
                  <tr key={a.id}>
                    <td>
                      <strong>{a.amount > 0 ? t('payroll.adjustments.more') : t('payroll.adjustments.less')}</strong>
                      <div>
                        <small className="muted">{[a.reason, a.createdBy, a.decisionNote].filter(Boolean).join(' · ')}</small>
                      </div>
                    </td>
                    <td dir="ltr">
                      {a.amount < 0 ? '−' : '+'}
                      {money(a.amount)}
                    </td>
                    <td>
                      <ApprovalPill approval={a.approval} />
                      {a.settled !== null && a.settled > 0 && (
                        <div>
                          <small className="muted">{t('payroll.paidOf', { paid: money(a.settled) })}</small>
                        </div>
                      )}
                    </td>
                    <td className="no-print">{approve && a.approval === 'Pending' && <Decide what="adjustments" id={a.id} label={a.reason} />}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {adjusting && <AdjustDialog view={view} onClose={() => setAdjusting(false)} />}
    </>
  )
}

function describe(t: TFunction, l: PayLine, lang: string, currency: PayslipView['currency'], daysInMonth: number) {
  if (l.kind !== 'Salary') return l.note ?? ''
  return t('payroll.salaryLine', {
    days: l.days,
    of: daysInMonth,
    from: l.from ? formatDate(l.from, lang) : '',
    to: l.to ? formatDate(l.to, lang) : '',
    monthly: formatMoney({ amount: l.monthlyAmount ?? 0, currency }, lang),
  })
}

/** A correction after closing (R09-03): more owed to the employee, or less. It counts once the CEO approves it. */
function AdjustDialog({ view, onClose }: { view: PayslipView; onClose: () => void }) {
  const { t } = useTranslation()
  const adjust = useAdjust()
  const [sign, setSign] = useState<'more' | 'less'>('more')
  const [amount, setAmount] = useState('')
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    const value = parseAmount(amount)!
    setProblem(null)
    adjust.mutate(
      { payslipId: view.id, amount: sign === 'more' ? value : -value, reason: reason.trim() },
      { onSuccess: onClose, onError: (e) => setProblem(refused(e, t)) },
    )
  }

  return (
    <Dialog
      open
      title={t('payroll.adjustments.add')}
      subtitle={t('payroll.adjustments.hint')}
      submitLabel={t('common.save')}
      submitting={adjust.isPending}
      check={() => ({ amount: parseAmount(amount) === null && t('form.amount') })}
      problem={problem}
      onClose={onClose}
      onSubmit={submit}
    >
      <label className="field">
        <span>{t('payroll.adjustments.direction')}</span>
        <select name="direction" value={sign} onChange={(e) => setSign(e.target.value as 'more' | 'less')}>
          <option value="more">{t('payroll.adjustments.more')}</option>
          <option value="less">{t('payroll.adjustments.less')}</option>
        </select>
      </label>
      <label className="field">
        <span>{t('payroll.items.amountIn', { currency: view.currency })}</span>
        <input name="amount" required inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('payroll.reason')}</span>
        <input name="reason" required value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
