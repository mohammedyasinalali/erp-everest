import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useAddContract, useContracts, usePayrollEmployee } from '../../payroll/api'
import type { ContractRow } from '../../payroll/types'
import { zeroOrMore } from '../../treasury/types'
import Decide, { ApprovalPill } from './Decide'
import { ShareTerms } from './ShareNotes'

/**
 * An employee's pay contract, in versions (R09-02, R09-03): the monthly salary from a day on and when it's paid. Pay is
 * worked out from approved versions only; a newer one takes over from its day and closed months never change.
 */
export default function ContractsPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const employee = usePayrollEmployee(id)
  const contracts = useContracts(id)
  const { state } = useAuth()
  const [adding, setAdding] = useState(false)

  return (
    <QueryState query={employee}>
      {(e) => (
        <>
          <nav className="crumbs" aria-label={t('common.breadcrumb')}>
            <Link to="/payroll">{t('payroll.title')}</Link>
            <span aria-hidden="true">›</span>
            <span>{e.fullName}</span>
          </nav>
          <div className="page-head">
            <div>
              <h1>{t('payroll.contracts.title', { name: e.fullName })}</h1>
              <p>
                {e.jobTitle} · {t(`departments.${e.department}`)} · {t('payroll.contracts.hired', { date: formatDate(e.hiredOn, i18n.language, { withYear: true }) })}
              </p>
            </div>
            <div className="actions">
              {/* The HR file is the admins'; payroll given to an employee doesn't open it. */}
              {state.user?.role === 'Admin' && (
                <Link className="btn" to={`/employees/${e.id}`}>
                  {t('payroll.contracts.profile')}
                </Link>
              )}
              <button type="button" className="btn primary" onClick={() => setAdding(true)}>
                {t('payroll.contracts.add')}
              </button>
            </div>
          </div>
          <section className="card" aria-labelledby="pc-list">
            <h2 id="pc-list">{t('payroll.contracts.versions')}</h2>
            <p className="muted">{t('payroll.contracts.hint')}</p>
            <QueryState query={contracts}>
              {(rows) => (rows.length === 0 ? <p className="empty">{t('payroll.contracts.none')}</p> : <Versions rows={rows} />)}
            </QueryState>
          </section>
          {adding && <ContractDialog employeeId={e.id} onClose={() => setAdding(false)} />}
        </>
      )}
    </QueryState>
  )
}

function Versions({ rows }: { rows: ContractRow[] }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('payroll.contracts.from')}</th>
            <th>{t('payroll.contracts.monthly')}</th>
            <th>{t('payroll.contracts.delay')}</th>
            <th>{t('payroll.status')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map((c) => (
            <tr key={c.id} className={c.approval === 'Rejected' ? 'muted' : undefined}>
              <td>{formatDate(c.effectiveFrom, lang, { withYear: true })}</td>
              <td>
                <strong>{formatMoney({ amount: c.monthlyAmount, currency: c.currency }, lang)}</strong>
                <ShareTerms contract={c} />
              </td>
              <td>{t('payroll.contracts.delayDays', { count: c.payDelayDays })}</td>
              <td>
                <ApprovalPill approval={c.approval} />
                <div>
                  <small className="muted">
                    {[c.note, c.createdBy, c.decidedBy && t('payroll.contracts.decidedBy', { by: c.decidedBy }), c.decisionNote].filter(Boolean).join(' · ')}
                  </small>
                </div>
              </td>
              <td>{c.canDecide && <Decide what="contracts" id={c.id} label={formatDate(c.effectiveFrom, lang, { withYear: true })} />}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function ContractDialog({ employeeId, onClose }: { employeeId: string; onClose: () => void }) {
  const { t } = useTranslation()
  const add = useAddContract()
  const [from, setFrom] = useState(todayIso())
  const [monthly, setMonthly] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [delay, setDelay] = useState('5')
  const [note, setNote] = useState('')
  // A management contract: the share of the profit, kept apart from the salary.
  const [shares, setShares] = useState(false)
  const [percent, setPercent] = useState('')
  const [basis, setBasis] = useState('')
  const [drawing, setDrawing] = useState('')
  const [guarantee, setGuarantee] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const optional = (text: string) => (text.trim() ? parseAmount(text) : null)

  function submit() {
    setProblem(null)
    add.mutate(
      { employeeId, body: { effectiveFrom: from, monthlyAmount: Number(monthly), currency, payDelayDays: Number(delay), note: note.trim() || null,
        monthlyDrawing: (shares && optional(drawing)) || 0,
        sharePercent: shares ? Number(percent) : null,
        shareBasis: shares ? basis.trim() : null,
        guarantee: shares ? optional(guarantee) : null,
      } },
      {
        onSuccess: onClose,
        onError: (e) =>
          setProblem(
            e instanceof ApiError && (e.code === 'month_closed' || e.code === 'duplicate')
              ? { fields: { effectiveFrom: t(`payroll.errors.${e.code}`) } }
              : refused(e, t, { effectiveFrom: t('payroll.errors.currencyDay') }),
          ),
      },
    )
  }

  return (
    <Dialog
      open
      title={t('payroll.contracts.add')}
      subtitle={t('payroll.contracts.addHint')}
      submitLabel={t('common.save')}
      submitting={add.isPending}
      onClose={onClose}
      onSubmit={submit}
      check={() => ({
        // Only a contract that is all share has no salary.
        monthlyAmount: !(shares && /^\s*0\s*$/.test(monthly)) && parseAmount(monthly) === null && t('form.amount'),
        sharePercent: shares && !(Number(percent) > 0 && Number(percent) <= 100 && zeroOrMore(percent)) && t('payroll.share.badPercent'),
        monthlyDrawing: shares && !!drawing.trim() && optional(drawing) === null && t('form.amount'),
        guarantee: shares && !!guarantee.trim() && optional(guarantee) === null && t('form.amount'),
      })}
      problem={problem}
    >
      <label className="field">
        <span>{t('payroll.contracts.from')}</span>
        <input name="effectiveFrom" type="date" required value={from} onChange={(e) => setFrom(e.target.value)} />
      </label>
      <div className="toolbar">
        <label className="field">
          <span>{t('payroll.contracts.monthly')}</span>
          <input name="monthlyAmount" required inputMode="decimal" value={monthly} onChange={(e) => setMonthly(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('payroll.contracts.currency')}</span>
          <select name="currency" value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c} value={c}>
                {c}
              </option>
            ))}
          </select>
        </label>
      </div>
      <label className="field">
        <span>{t('payroll.contracts.delay')}</span>
        <input name="payDelayDays" type="number" required min={1} max={15} value={delay} onChange={(e) => setDelay(e.target.value)} />
      </label>
      <div className="checks">
        <label>
          <input type="checkbox" checked={shares} onChange={(e) => setShares(e.target.checked)} />
          <span>{t('payroll.share.has')}</span>
        </label>
      </div>
      {shares && (
        <>
          <label className="field">
            <span>{t('payroll.share.percent')}</span>
            <input name="sharePercent" required inputMode="decimal" dir="ltr" value={percent} onChange={(e) => setPercent(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('payroll.share.basis')}</span>
            <input name="shareBasis" required maxLength={500} value={basis} onChange={(e) => setBasis(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('payroll.share.drawingField')}</span>
            <input name="monthlyDrawing" inputMode="decimal" dir="ltr" value={drawing} onChange={(e) => setDrawing(e.target.value)} />
            <small className="muted">{t('payroll.share.drawingHint')}</small>
          </label>
          <label className="field">
            <span>{t('payroll.share.guaranteeField')}</span>
            <input name="guarantee" inputMode="decimal" dir="ltr" value={guarantee} onChange={(e) => setGuarantee(e.target.value)} />
            <small className="muted">{t('payroll.share.guaranteeHint')}</small>
          </label>
        </>
      )}
      <label className="field">
        <span>{t('payroll.contracts.note')}</span>
        <input name="note" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
