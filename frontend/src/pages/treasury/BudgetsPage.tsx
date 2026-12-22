import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, isolated, parseAmount, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import {
  useBudgetMonth,
  useDecideBudget,
  useDecideOverrun,
  useProposeBudget,
  useRequestOverrun,
  useSaveCostCentre,
} from '../../treasury/api'
import { bookingRefusals, overrunAsked } from '../../treasury/booking'
import {
  allocationBases,
  consumptionTone,
  spendingClasses,
  zeroOrMore,
  type AllocationBase,
  type BudgetRow,
  type CostCentreRow,
  type OverrunRow,
} from '../../treasury/types'

const tonePill = { ok: 'pill ok', warn: 'pill warn', bad: 'pill rejected', muted: 'pill muted' } as const

/** "2026-11" for the month input; the API takes the month's first day. */
const monthOf = (iso: string) => iso.slice(0, 7)

/**
 * Department budgets (R08-02): each cost centre's month per currency, against what's spent and still owed; the deputy
 * proposes and the CEO approves; spending past a budget waits for the CEO's leave.
 */
export default function BudgetsPage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const user = state.user
  const [params, setParams] = useSearchParams()
  const [thisMonth] = useState(() => monthOf(new Date().toISOString()))
  const month = /^\d{4}-\d{2}$/.test(params.get('month') ?? '') ? params.get('month')! : thisMonth
  const query = useBudgetMonth(`${month}-01`)
  const [proposing, setProposing] = useState<{ centreId?: string; currency?: Currency } | null>(null)
  // A refused payment links here with the overrun request ready: its centre, currency and how much more.
  const [asking, setAsking] = useState<{ centreId?: string; currency?: Currency; amount?: string } | null>(() => overrunAsked(params))
  const [editing, setEditing] = useState<CostCentreRow | 'new' | null>(null)
  const governs = can(user, 'treasury.govern')
  // Only the CEO's own budget is in force at once; anyone else's waits for a second person.
  const setsAlone = user?.position === 'Ceo'

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/treasury">{t('treasury.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('budgets.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('budgets.title')}</h1>
          <p>{t('budgets.subtitle')}</p>
        </div>
        <div className="actions">
          <Link to="/treasury/budgets/allocation" className="btn">
            {t('budgets.allocation.title')}
          </Link>
          {can(user, 'treasury.record') && (
            <button type="button" className="btn" onClick={() => setAsking({})}>
              {t('budgets.overruns.ask')}
            </button>
          )}
          {can(user, 'treasury.supervise') && (
            <button type="button" className="btn primary" onClick={() => setProposing({})}>
              {setsAlone ? t('budgets.set') : t('budgets.propose')}
            </button>
          )}
        </div>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('budgets.month')}</span>
          <input type="month" value={month} onChange={(e) => e.target.value && setParams({ month: e.target.value })} />
        </label>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            <section className="card" aria-labelledby="b-rows">
              <h2 id="b-rows">{t('budgets.centres')}</h2>
              {v.rows.length === 0 ? (
                <p className="empty">{t('budgets.none')}</p>
              ) : (
                <BudgetTable rows={v.rows} onAsk={can(user, 'treasury.record') ? (r) => setAsking({ centreId: r.costCentreId, currency: r.currency }) : undefined} />
              )}
              <p className="muted">{t('budgets.howCounted')}</p>
            </section>
            <Overruns rows={v.overruns} />
            <section className="card" aria-labelledby="b-cc">
              <h2 id="b-cc">{t('budgets.costCentres.title')}</h2>
              <CentreTable centres={v.costCentres} onEdit={governs ? setEditing : undefined} />
              {governs && (
                <button type="button" className="btn" onClick={() => setEditing('new')}>
                  {t('budgets.costCentres.add')}
                </button>
              )}
            </section>
            {proposing && (
              <ProposeDialog centres={v.costCentres} month={month} preset={proposing} setsAlone={setsAlone} onClose={() => setProposing(null)} />
            )}
            {asking && (
              <OverrunDialog
                centres={v.costCentres}
                month={month}
                preset={asking}
                onClose={() => {
                  setAsking(null)
                  if (params.has('ask')) setParams({ month }, { replace: true })
                }}
              />
            )}
            {editing && <CentreDialog centre={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
          </>
        )}
      </QueryState>
    </>
  )
}

function BudgetTable({ rows, onAsk }: { rows: BudgetRow[]; onAsk?: (r: BudgetRow) => void }) {
  const { t, i18n } = useTranslation()
  const decide = useDecideBudget()
  const [rejecting, setRejecting] = useState<string | null>(null)
  const money = (amount: number | null, currency: Currency) => (amount === null ? '—' : formatMoney({ amount, currency }, i18n.language))
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('budgets.columns.centre')}</th>
            <th>{t('budgets.columns.budget')}</th>
            <th>{t('budgets.columns.spent')}</th>
            <th>{t('budgets.columns.committed')}</th>
            <th>{t('budgets.columns.remaining')}</th>
            <th>{t('budgets.columns.consumption')}</th>
            <th>{t('budgets.columns.byClass')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const tone = consumptionTone(r)
            return (
              <tr key={`${r.costCentreId}-${r.currency}`}>
                <td>
                  <strong>{r.code}</strong> · {r.name} <small className="muted">({r.currency})</small>
                </td>
                <td>
                  {money(r.budget, r.currency)}
                  {r.overruns > 0 && (
                    <small className="muted"> + {t('budgets.overrunsAllowed', { money: isolated(money(r.overruns, r.currency)) })}</small>
                  )}
                  {r.pending && (
                    <div>
                      <small className="pill info">
                        {t('budgets.pending', { money: isolated(money(r.pending.amount, r.currency)), by: r.pending.by ?? '—' })}
                      </small>
                      {r.pending.canDecide && (
                        <span className="inline-actions">
                          <button type="button" className="btn sm" disabled={decide.isPending}
                            onClick={() => decide.mutate({ id: r.pending!.id, approve: true })}>
                            {t('budgets.approve')}
                          </button>
                          <button type="button" className="btn sm" onClick={() => setRejecting(r.pending!.id)}>
                            {t('budgets.reject')}
                          </button>
                        </span>
                      )}
                    </div>
                  )}
                </td>
                <td>{money(r.spent, r.currency)}</td>
                <td>{money(r.committed, r.currency)}</td>
                <td>{money(r.remaining, r.currency)}</td>
                <td>
                  <span className={tonePill[tone]}>
                    {r.unbudgeted ? t('budgets.unbudgeted') : r.consumption === null ? '—' : `${r.consumption}%`}
                  </span>
                  {r.over && <small className="muted"> {t('budgets.over')}</small>}
                </td>
                <td>
                  <small>
                    {spendingClasses
                      .filter((c) => r.byClass[c])
                      .map((c) => `${t(`budgets.classes.${c}`)}: ${isolated(money(r.byClass[c]!, r.currency))}`)
                      .join(' · ') || '—'}
                  </small>
                </td>
                <td>
                  {onAsk && r.budget !== null && (
                    <button type="button" className="btn sm" onClick={() => onAsk(r)}>
                      {t('budgets.overruns.ask')}
                    </button>
                  )}
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
      {rejecting && (
        <ReasonDialog
          title={t('budgets.rejectTitle')}
          onClose={() => setRejecting(null)}
          onSubmit={(note) => decide.mutateAsync({ id: rejecting, approve: false, note })}
        />
      )}
    </div>
  )
}

function Overruns({ rows }: { rows: OverrunRow[] }) {
  const { t, i18n } = useTranslation()
  const decide = useDecideOverrun()
  const [rejecting, setRejecting] = useState<string | null>(null)
  if (rows.length === 0) return null
  const pill = { Pending: 'pill warn', Approved: 'pill ok', Rejected: 'pill rejected' } as const
  return (
    <section className="card" aria-labelledby="b-over">
      <h2 id="b-over">{t('budgets.overruns.title')}</h2>
      <div className="table-wrap">
        <table className="data">
          <thead>
            <tr>
              <th>{t('budgets.columns.centre')}</th>
              <th>{t('budgets.overruns.amount')}</th>
              <th>{t('budgets.overruns.reason')}</th>
              <th>{t('budgets.overruns.requestedBy')}</th>
              <th>{t('budgets.overruns.status')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((o) => (
              <tr key={o.id}>
                <td>{o.costCentre}</td>
                <td>{formatMoney({ amount: o.amount, currency: o.currency }, i18n.language)}</td>
                <td>
                  {o.reason}
                  {o.decisionNote && <small className="muted"> · {o.decisionNote}</small>}
                </td>
                <td>
                  {o.requestedBy ?? '—'} <small className="muted">{formatDate(o.requestedAt.slice(0, 10), i18n.language)}</small>
                </td>
                <td>
                  <span className={pill[o.status]}>{t(`budgets.overruns.statuses.${o.status}`)}</span>
                  {o.canDecide && (
                    <span className="inline-actions">
                      <button type="button" className="btn sm" disabled={decide.isPending}
                        onClick={() => decide.mutate({ id: o.id, approve: true })}>
                        {t('budgets.approve')}
                      </button>
                      <button type="button" className="btn sm" onClick={() => setRejecting(o.id)}>
                        {t('budgets.reject')}
                      </button>
                    </span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {rejecting && (
        <ReasonDialog
          title={t('budgets.overruns.rejectTitle')}
          onClose={() => setRejecting(null)}
          onSubmit={(note) => decide.mutateAsync({ id: rejecting, approve: false, note })}
        />
      )}
    </section>
  )
}

function CentreTable({ centres, onEdit }: { centres: CostCentreRow[]; onEdit?: (c: CostCentreRow) => void }) {
  const { t } = useTranslation()
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('budgets.costCentres.code')}</th>
            <th>{t('budgets.costCentres.name')}</th>
            <th>{t('budgets.costCentres.department')}</th>
            <th>{t('budgets.costCentres.rule')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {centres.map((c) => (
            <tr key={c.id} className={c.isActive ? undefined : 'muted'}>
              <td>{c.code}</td>
              <td>
                {c.name}
                {!c.isActive && <small className="pill muted">{t('budgets.costCentres.closed')}</small>}
              </td>
              <td>{c.department ? t(`departments.${c.department}`) : t('budgets.costCentres.general')}</td>
              <td>{t(`budgets.bases.${c.allocationBase}`)}</td>
              <td>
                {onEdit && (
                  <button type="button" className="btn sm" onClick={() => onEdit(c)}>
                    {t('common.edit')}
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function ProposeDialog({
  centres,
  month,
  preset,
  setsAlone,
  onClose,
}: {
  centres: CostCentreRow[]
  month: string
  preset: { centreId?: string; currency?: Currency }
  setsAlone: boolean
  onClose: () => void
}) {
  const { t } = useTranslation()
  const propose = useProposeBudget()
  const [centreId, setCentreId] = useState(preset.centreId ?? '')
  const [currency, setCurrency] = useState<Currency>(preset.currency ?? 'USD')
  const [forMonth, setForMonth] = useState(month)
  const [amount, setAmount] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    setProblem(null)
    propose.mutate(
      { costCentreId: centreId, month: `${forMonth}-01`, currency, amount: Number(amount), note: note.trim() || null },
      {
        onSuccess: onClose,
        onError: (e) =>
          setProblem(e instanceof ApiError && e.code === 'pending_exists' ? { text: t('budgets.errors.pendingExists') } : refused(e, t, bookingRefusals(t))),
      },
    )
  }

  return (
    <Dialog
      open
      title={setsAlone ? t('budgets.set') : t('budgets.propose')}
      subtitle={setsAlone ? t('budgets.setNote') : t('budgets.proposeNote')}
      submitLabel={t('common.save')}
      submitting={propose.isPending}
      // Zero is a budget too: nothing may be spent without an approved overrun.
      check={() => ({ amount: !zeroOrMore(amount) && t('treasury.zeroOrMore') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <CentrePicker centres={centres} value={centreId} onChange={setCentreId} />
      <div className="toolbar">
        <label className="field">
          <span>{t('budgets.month')}</span>
          <input name="month" type="month" required value={forMonth} onChange={(e) => setForMonth(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select name="currency" value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('budgets.columns.budget')}</span>
          <input name="amount" required inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('budgets.note')}</span>
        <input name="note" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function OverrunDialog({
  centres,
  month,
  preset,
  onClose,
}: {
  centres: CostCentreRow[]
  month: string
  preset: { centreId?: string; currency?: Currency; amount?: string }
  onClose: () => void
}) {
  const { t } = useTranslation()
  const ask = useRequestOverrun()
  const [centreId, setCentreId] = useState(preset.centreId ?? '')
  const [currency, setCurrency] = useState<Currency>(preset.currency ?? 'USD')
  const [forMonth, setForMonth] = useState(month)
  const [amount, setAmount] = useState(preset.amount ?? '')
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    setProblem(null)
    ask.mutate(
      { costCentreId: centreId, month: `${forMonth}-01`, currency, amount: parseAmount(amount)!, reason: reason.trim() },
      { onSuccess: onClose, onError: (e) => setProblem(refused(e, t, bookingRefusals(t))) },
    )
  }

  return (
    <Dialog
      open
      title={t('budgets.overruns.ask')}
      subtitle={t('budgets.overruns.askNote')}
      submitLabel={t('budgets.overruns.send')}
      submitting={ask.isPending}
      check={() => ({ amount: parseAmount(amount) === null && t('form.amount') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <CentrePicker centres={centres} value={centreId} onChange={setCentreId} />
      <div className="toolbar">
        <label className="field">
          <span>{t('budgets.month')}</span>
          <input name="month" type="month" required value={forMonth} onChange={(e) => setForMonth(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select name="currency" value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('budgets.overruns.amount')}</span>
          <input name="amount" required inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('budgets.overruns.reason')}</span>
        <input name="reason" required value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}

function CentreDialog({ centre, onClose }: { centre: CostCentreRow | null; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useSaveCostCentre()
  const [code, setCode] = useState('')
  const [name, setName] = useState(centre?.name ?? '')
  const [department, setDepartment] = useState('')
  const [base, setBase] = useState<AllocationBase>(centre?.allocationBase ?? 'NotAllocated')
  const [active, setActive] = useState(centre?.isActive ?? true)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const departments = ['Management', 'Agents', 'Admissions', 'Documents', 'HumanResources', 'Finance', 'Sales', 'Marketing', 'IT']

  function submit() {
    setProblem(null)
    save.mutate(
      centre
        ? { id: centre.id, body: { name: name.trim(), allocationBase: base, isActive: active } }
        : { body: { code: code.trim(), name: name.trim(), department: department || null, allocationBase: base, isActive: true } },
      {
        onSuccess: onClose,
        onError: (e) => setProblem(refused(e, t, { code: t('budgets.costCentres.codeTaken') })),
      },
    )
  }

  return (
    <Dialog
      open
      title={centre ? `${centre.code} · ${centre.name}` : t('budgets.costCentres.add')}
      subtitle={t('budgets.costCentres.ruleNote')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {!centre && (
        <div className="toolbar">
          <label className="field">
            <span>{t('budgets.costCentres.code')}</span>
            <input name="code" required dir="ltr" maxLength={20} value={code} onChange={(e) => setCode(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('budgets.costCentres.department')}</span>
            <select name="department" value={department} onChange={(e) => setDepartment(e.target.value)}>
              <option value="">{t('budgets.costCentres.general')}</option>
              {departments.map((d) => (
                <option key={d} value={d}>
                  {t(`departments.${d}`)}
                </option>
              ))}
            </select>
          </label>
        </div>
      )}
      <label className="field">
        <span>{t('budgets.costCentres.name')}</span>
        <input name="name" required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('budgets.costCentres.rule')}</span>
        <select name="allocationBase" value={base} onChange={(e) => setBase(e.target.value as AllocationBase)}>
          {allocationBases.map((b) => (
            <option key={b} value={b}>
              {t(`budgets.bases.${b}`)}
            </option>
          ))}
        </select>
      </label>
      {centre && (
        <div className="checks">
          <label>
            <input name="isActive" type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
            <span>{t('budgets.costCentres.active')}</span>
          </label>
        </div>
      )}
    </Dialog>
  )
}

function CentrePicker({ centres, value, onChange }: { centres: CostCentreRow[]; value: string; onChange: (id: string) => void }) {
  const { t } = useTranslation()
  return (
    <label className="field">
      <span>{t('budgets.columns.centre')}</span>
      <select name="costCentreId" required value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">—</option>
        {centres
          .filter((c) => c.isActive)
          .map((c) => (
            <option key={c.id} value={c.id}>
              {c.code} · {c.name}
            </option>
          ))}
      </select>
    </label>
  )
}

function ReasonDialog({ title, onClose, onSubmit }: { title: string; onClose: () => void; onSubmit: (reason: string) => Promise<unknown> }) {
  const { t } = useTranslation()
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [busy, setBusy] = useState(false)
  return (
    <Dialog
      open
      danger
      title={title}
      submitLabel={t('budgets.reject')}
      submitting={busy}
      problem={problem}
      onSubmit={() => {
        setProblem(null)
        setBusy(true)
        onSubmit(reason.trim()).then(onClose, (e: unknown) => {
          setBusy(false)
          setProblem(refused(e, t))
        })
      }}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('budgets.reason')}</span>
        <input name="note" required value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
