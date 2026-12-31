import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { companyDay, formatDate, formatMoney, formatMoneyList, formatMonth, parseAmount, sumByCurrency, todayIso, type Money } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useAddItem, useCloseMonth, useDispute, usePayrollMonth, useSettleDispute } from '../../payroll/api'
import { previousMonth, type ItemRow, type MonthView, type PayItemKind } from '../../payroll/types'
import Decide, { ApprovalPill } from './Decide'
import { ShareWorking } from './ShareNotes'

/**
 * A payroll month (R09-02): what each employee earns on the month's actual days from their approved contract, the
 * month's overtime, incentives and deductions, and closing it into payslips that never change afterwards.
 */
export default function PayrollPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const month = /^\d{4}-\d{2}$/.test(params.get('month') ?? '') ? params.get('month')! : previousMonth(todayIso())
  const query = usePayrollMonth(month)
  const { state } = useAuth()

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('payroll.title')}</h1>
          <p>{t('payroll.subtitle')}</p>
        </div>
        <div className="actions">
          {can(state.user, 'payroll.approve') && (
            <Link className="btn" to="/payroll/approvals">
              {t('payroll.approvalsTitle')}
            </Link>
          )}
          <input
            type="month"
            aria-label={t('payroll.month')}
            value={month}
            onChange={(e) => e.target.value && setParams({ month: e.target.value })}
          />
        </div>
      </div>
      <QueryState query={query}>{(view) => <Month view={view} />}</QueryState>
    </>
  )
}

function Month({ view }: { view: MonthView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [y, m] = view.month.split('-').map(Number)
  const key = view.month.slice(0, 7)
  const close = useCloseMonth()
  const [closing, setClosing] = useState(false)
  const [adding, setAdding] = useState(false)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const nets: Money[] = view.rows.filter((r) => r.currency && r.net !== 0).map((r) => ({ amount: r.net, currency: r.currency! }))
  const paid: Money[] = view.rows.filter((r) => r.currency && r.paid).map((r) => ({ amount: r.paid!, currency: r.currency! }))
  const payable = view.rows.filter((r) => r.problem === null)
  /** Whose contract version, or whose item, still waits for the CEO: the month doesn't close over it. */
  const waiting =
    view.cannotClose === 'contract_pending'
      ? view.rows.filter((r) => r.contractWaiting).map((r) => r.employee)
      : view.cannotClose === 'items_pending'
        ? [...new Set(view.items.filter((i) => i.approval === 'Pending' && !i.disputed).map((i) => i.employee))]
        : []
  /** Never paid with the month: when it closes they move into the next one, still contested. */
  const contested = view.items.filter((i) => i.disputed && i.approval !== 'Rejected').length
  /** On the month with no approved contract paying any of its days: closing makes them no payslip. */
  const without = view.rows.filter((r) => r.problem === 'no_contract').map((r) => r.employee)

  return (
    <>
      <div className="boxes">
        <StatBox label={formatMonth(y, m, lang)} value={view.closed ? t('payroll.closed') : t('payroll.open')} note={
          <small className="muted">
            {view.closed && view.closedAt
              ? t('payroll.closedBy', { by: view.closedBy ?? '', date: formatDate(companyDay(view.closedAt), lang, { withYear: true }) })
              : t('payroll.employees', { count: payable.length })}
          </small>
        } />
        <StatBox label={t('payroll.net')} value={formatMoneyList(sumByCurrency(nets), lang)} />
        {view.closed && <StatBox label={t('payroll.paid')} value={formatMoneyList(sumByCurrency(paid), lang)} />}
      </div>

      {!view.closed && (
        <section className="card" aria-labelledby="pay-close">
          <h2 id="pay-close">{t('payroll.closeTitle')}</h2>
          <p className="muted">{t('payroll.closeHint')}</p>
          {contested > 0 && <p className="muted">{t('payroll.closeCarry', { count: contested })}</p>}
          {view.cannotClose && <p className="notice">{t(`payroll.cannotClose.${view.cannotClose}`, { who: waiting.join('، ') })}</p>}
          <button type="button" className="btn primary" disabled={view.cannotClose !== null || payable.length === 0} onClick={() => { setProblem(null); setClosing(true) }}>
            {t('payroll.close', { month: formatMonth(y, m, lang) })}
          </button>
        </section>
      )}

      <section className="card" aria-labelledby="pay-rows">
        <h2 id="pay-rows">{t('payroll.rowsTitle')}</h2>
        {view.rows.length === 0 ? (
          <p className="empty">{t('payroll.noEmployees')}</p>
        ) : (
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('payroll.employee')}</th>
                  <th>{t('payroll.days')}</th>
                  <th>{t('payroll.gross')}</th>
                  <th>{t('payroll.deductions')}</th>
                  <th>{t('payroll.net')}</th>
                  <th>{t('payroll.status')}</th>
                </tr>
              </thead>
              <tbody>
                {view.rows.map((r) => {
                  const money = (amount: number) => (r.currency ? formatMoney({ amount, currency: r.currency }, lang) : '—')
                  return (
                    <tr key={r.employeeId}>
                      <td>
                        <Link to={`/payroll/employees/${r.employeeId}`}>{r.employee}</Link>
                        <div><small className="muted">{t(`departments.${r.department}`)}</small></div>
                      </td>
                      <td>{t('payroll.daysOf', { paid: r.paidDays, days: r.daysInMonth })}</td>
                      <td dir="ltr">{money(r.gross)}</td>
                      <td dir="ltr">{r.deductions ? money(r.deductions) : '—'}</td>
                      <td dir="ltr"><strong>{money(r.net)}</strong></td>
                      <td>
                        {r.contractWaiting ? (
                          <span className="pill warn">{t('payroll.contractWaiting')}</span>
                        ) : r.problem ? (
                          <span className="pill warn">{t(`payroll.problems.${r.problem}`)}</span>
                        ) : r.payslipId ? (
                          <>
                            <Link to={`/payroll/payslips/${r.payslipId}`}>{t('payroll.payslip')}</Link>
                            <div>
                              <small className="muted">
                                {t('payroll.paidOf', { paid: money(r.paid ?? 0) })}
                                {r.dueOn && ` · ${t('payroll.due', { date: formatDate(r.dueOn, lang, { withYear: true }) })}`}
                              </small>
                            </div>
                          </>
                        ) : (
                          <span className="pill info">{t('payroll.draft')}</span>
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="card" aria-labelledby="pay-items">
        <div className="toolbar">
          <h2 id="pay-items">{t('payroll.items.title')}</h2>
          {!view.closed && payable.length > 0 && (
            <button type="button" className="btn" onClick={() => setAdding(true)}>
              {t('payroll.items.add')}
            </button>
          )}
        </div>
        <p className="muted">{t('payroll.items.hint')}</p>
        {view.items.length === 0 ? (
          <p className="empty">{t('payroll.items.none')}</p>
        ) : (
          <Items items={view.items} closed={view.closed} />
        )}
      </section>

      {adding && <ItemDialog view={view} month={key} onClose={() => setAdding(false)} />}
      <Dialog
        open={closing}
        title={t('payroll.close', { month: formatMonth(y, m, lang) })}
        submitLabel={t('payroll.closeConfirm')}
        submitting={close.isPending}
        problem={problem}
        onClose={() => setClosing(false)}
        onSubmit={() =>
          close.mutate(key, {
            onSuccess: () => setClosing(false),
            onError: (e) => {
              // Something came to wait for the CEO since the page loaded: the refusal names whose.
              const who = e instanceof ApiError && Array.isArray(e.details.employees) ? (e.details.employees as string[]).join('، ') : ''
              setProblem({
                text:
                  e instanceof ApiError && e.code
                    ? t(`payroll.cannotClose.${e.code}`, { who, defaultValue: t('common.saveError') })
                    : t('common.saveError'),
              })
            },
          })
        }
      >
        <p>{t('payroll.closeWarning', { count: payable.length })}</p>
        {without.length > 0 && <p className="notice">{t('payroll.closeWithout', { names: without.join('، ') })}</p>}
      </Dialog>
    </>
  )
}

function Items({ items, closed }: { items: ItemRow[]; closed: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const dispute = useDispute()
  const settle = useSettleDispute()
  const [disputing, setDisputing] = useState<ItemRow | null>(null)
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submitDispute() {
    if (!disputing) return
    setProblem(null)
    dispute.mutate(
      { id: disputing.id, note: note.trim() },
      {
        onSuccess: () => setDisputing(null),
        onError: (e) =>
          setProblem(
            e instanceof ApiError && e.code === 'month_closed'
              ? { text: t('payroll.errors.month_closed') }
              : refused(e, t, { item: t('payroll.errors.changed') }),
          ),
      },
    )
  }

  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('payroll.employee')}</th>
            <th>{t('payroll.items.kind')}</th>
            <th>{t('payroll.items.amount')}</th>
            <th>{t('payroll.status')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {items.map((i) => {
            const label = `${i.employee} · ${t(`payroll.itemKinds.${i.kind}`)}`
            const open = !closed && i.payslipId === null
            return (
              <tr key={i.id}>
                <td>{i.employee}</td>
                <td>
                  {t(`payroll.itemKinds.${i.kind}`)}
                  <div><small className="muted">{i.note}{i.createdBy && ` · ${i.createdBy}`}</small></div>
                  {i.calculation && <ShareWorking calculation={i.calculation} currency={i.currency} />}
                  {i.disputeNote && i.disputed && <div><small className="muted">{t('payroll.items.contested', { note: i.disputeNote })}</small></div>}
                  {i.decisionNote && <div><small className="muted">{i.decisionNote}</small></div>}
                </td>
                <td dir="ltr">{i.kind === 'Deduction' ? '−' : ''}{formatMoney({ amount: i.amount, currency: i.currency }, lang)}</td>
                <td><ApprovalPill approval={i.approval} disputed={i.disputed} /></td>
                <td>
                  {open && (
                    <span className="toolbar">
                      {i.canDecide && <Decide what="items" id={i.id} label={label} />}
                      {i.canRefuse && <Decide what="items" id={i.id} label={label} only="refuse" />}
                      {i.approval !== 'Rejected' && !i.disputed && (
                        <button type="button" className="btn small" onClick={() => { setNote(''); setProblem(null); setDisputing(i) }}>
                          {t('payroll.items.dispute')}
                        </button>
                      )}
                      {i.disputed && (
                        <button type="button" className="btn small" disabled={settle.isPending} onClick={() => settle.mutate(i.id)}>
                          {t('payroll.items.settle')}
                        </button>
                      )}
                    </span>
                  )}
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
      <Dialog
        open={disputing !== null}
        title={t('payroll.items.dispute')}
        subtitle={disputing ? `${disputing.employee} · ${t(`payroll.itemKinds.${disputing.kind}`)}` : undefined}
        submitLabel={t('payroll.items.dispute')}
        submitting={dispute.isPending}
        problem={problem}
        onClose={() => setDisputing(null)}
        onSubmit={submitDispute}
      >
        <p className="muted">{t('payroll.items.disputeHint')}</p>
        <label className="field">
          <span>{t('payroll.items.contestedWhat')}</span>
          <input name="note" required value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
        </label>
      </Dialog>
    </div>
  )
}

function ItemDialog({ view, month, onClose }: { view: MonthView; month: string; onClose: () => void }) {
  const { t } = useTranslation()
  const add = useAddItem()
  const employees = view.rows.filter((r) => r.problem === null)
  const [employeeId, setEmployeeId] = useState(employees[0]?.employeeId ?? '')
  const [kind, setKind] = useState<PayItemKind>('Overtime')
  const [amount, setAmount] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const currency = employees.find((e) => e.employeeId === employeeId)?.currency
  // A share is worked out from the contract and a closed period's profit, never typed.
  const share = kind === 'Share'
  const last = previousMonth(`${month}-01`)
  const [profit, setProfit] = useState('')
  const [from, setFrom] = useState(last)
  const [to, setTo] = useState(last)

  function submit() {
    setProblem(null)
    add.mutate(
      {
        employeeId,
        month: `${month}-01`,
        kind,
        amount: share ? 0 : parseAmount(amount)!,
        note: note.trim(),
        ...(share && { profit: Number(profit), shareFrom: `${from}-01`, shareTo: `${to}-01` }),
      },
      {
        onSuccess: onClose,
        onError: (e) => {
          const code = e instanceof ApiError ? e.code : undefined
          if (code === 'no_contract') return setProblem({ fields: { employeeId: t('payroll.errors.no_contract') } })
          if (code === 'share_open' || code === 'share_taken') return setProblem({ fields: { shareTo: t(`payroll.errors.${code}`) } })
          setProblem(
            code === 'month_closed'
              ? { text: t('payroll.errors.month_closed') }
              : refused(e, t, share ? { employeeId: t('payroll.errors.noShare'), profit: t('payroll.errors.share_covered'), shareTo: t('payroll.errors.shareTo') } : {}),
          )
        },
      },
    )
  }

  return (
    <Dialog
      open
      title={t('payroll.items.add')}
      submitLabel={t('common.save')}
      submitting={add.isPending}
      onClose={onClose}
      onSubmit={submit}
      check={() => ({
        amount: !share && parseAmount(amount) === null && t('form.amount'),
        profit: share && !/^\s*-?\d+(\.\d{1,2})?\s*$/.test(profit) && t('payroll.share.badProfit'),
        shareTo: share && to < from && t('payroll.share.badRange'),
      })}
      problem={problem}
    >
      <label className="field">
        <span>{t('payroll.employee')}</span>
        <select name="employeeId" required value={employeeId} onChange={(e) => setEmployeeId(e.target.value)}>
          {employees.map((e) => (
            <option key={e.employeeId} value={e.employeeId}>
              {e.employee}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('payroll.items.kind')}</span>
        <select name="kind" value={kind} onChange={(e) => setKind(e.target.value as PayItemKind)}>
          {(['Overtime', 'Incentive', 'Deduction', 'Share'] as const).map((k) => (
            <option key={k} value={k}>
              {t(`payroll.itemKinds.${k}`)}
            </option>
          ))}
        </select>
      </label>
      {share ? (
        <>
          <p className="muted">{t('payroll.share.itemHint')}</p>
          <div className="field-row">
            <label className="field">
              <span>{t('payroll.share.from')}</span>
              <input name="shareFrom" type="month" required max={last} value={from} onChange={(e) => setFrom(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('payroll.share.to')}</span>
              <input name="shareTo" type="month" required max={last} value={to} onChange={(e) => setTo(e.target.value)} />
            </label>
          </div>
          <label className="field">
            <span>{t('payroll.share.profitIn', { currency: currency ?? '' })}</span>
            <input name="profit" required inputMode="decimal" dir="ltr" value={profit} onChange={(e) => setProfit(e.target.value)} />
          </label>
        </>
      ) : (
        <label className="field">
          <span>{t('payroll.items.amountIn', { currency: currency ?? '' })}</span>
          <input name="amount" required inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
      )}
      <label className="field">
        <span>{t('payroll.items.note')}</span>
        <input name="note" required value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
