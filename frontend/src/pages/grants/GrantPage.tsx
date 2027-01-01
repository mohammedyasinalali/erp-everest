import { useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import {
  useApproveGrantLoss,
  useCancelSale,
  useGrant,
  useGrantMarket,
  useGrantTerms,
  useRequestGrantLoss,
  useSellGrant,
  useSwapGrant,
  useTrackSale,
  useValueGrant,
  useWithdrawGrant,
} from '../../grants/api'
import {
  cancellations,
  issuances,
  resultTone,
  withdrawals,
  type GrantDetail,
  type GrantIssuance,
  type GrantSaleCancellation,
  type GrantSaleRow,
  type WithdrawalReason,
} from '../../grants/types'
import { formatDate, formatMoney, isolated, parseAmount, todayIso, type Currency } from '../../lib/format'
import { useUniversities } from '../../students/api'
import { emptySale, grantProblem, saleBody, saleCheck, saleProblem, type SaleDraft } from '../../grants/sale'
import { termsBody, termsCheck, termsDraft } from '../../grants/terms'
import AttemptsCard from './AttemptsCard'
import { SaleFields } from './SaleFields'
import TermsFields from './TermsFields'

type Action = 'terms' | 'value' | 'market' | 'approve' | 'request' | 'sell' | 'swap' | 'withdraw'

/** One grant (record SCH): what it covers, its capital, its sale and everything that happened to it (R06). */
export default function GrantPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const query = useGrant(id)
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/grants">{t('grants.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{query.data ? <bdi>G-{query.data.grant.number}</bdi> : '…'}</span>
      </nav>
      <QueryState query={query}>{(d) => <GrantView d={d} />}</QueryState>
    </>
  )
}

function GrantView({ d }: { d: GrantDetail }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const user = state.user
  const g = d.grant
  const [action, setAction] = useState<Action | null>(null)
  const valueGrant = useValueGrant(g.id)
  const market = useGrantMarket(g.id)
  const approveLoss = useApproveGrantLoss(g.id)
  const requestLoss = useRequestGrantLoss(g.id)
  const money = (amount: number | null) => (amount === null ? '—' : <bdi>{formatMoney({ amount, currency: g.currency }, i18n.language)}</bdi>)
  const date = (iso: string | null) => (iso ? formatDate(iso, i18n.language, { withYear: true }) : '—')
  const inStock = g.status === 'InStock'
  const ownCapital = g.source !== 'CommissionInKind' && g.source !== 'Purchased'

  return (
    <>
      <div className="page-head">
        <div>
          <h1>
            <bdi>G-{g.number}</bdi> · {g.university}
          </h1>
          <p>
            {t(`grants.sources.${g.source}`)}
            {g.partner && ` · ${g.partner}`} · {t(`grants.statuses.${g.status}`)}
          </p>
        </div>
        <div className="actions">
          {(inStock || g.status === 'Sold') && can(user, 'grants.manage') && (
            <button type="button" className="btn" onClick={() => setAction('terms')}>
              {t('grants.actions.terms')}
            </button>
          )}
          {inStock && ownCapital && can(user, 'grants.value') && (
            <button type="button" className="btn" onClick={() => setAction('value')}>
              {t('grants.actions.value')}
            </button>
          )}
          {inStock && g.valuation !== null && can(user, 'grants.approve-loss') && (
            <button type="button" className="btn" onClick={() => setAction('approve')}>
              {t('grants.actions.approveLoss')}
            </button>
          )}
          {inStock && g.valuation !== null && can(user, 'grants.sell') && !can(user, 'grants.approve-loss') && (
            <button type="button" className="btn" onClick={() => setAction('request')}>
              {t('grants.actions.requestLoss')}
            </button>
          )}
          {inStock && can(user, 'grants.manage') && (
            <button type="button" className="btn" onClick={() => setAction('market')}>
              {t('grants.actions.market')}
            </button>
          )}
          {(inStock || g.status === 'Sold') && can(user, 'grants.manage') && (
            <button type="button" className="btn" onClick={() => setAction('swap')}>
              {t('grants.actions.swap')}
            </button>
          )}
          {inStock && can(user, 'grants.manage') && (
            <button type="button" className="btn" onClick={() => setAction('withdraw')}>
              {t('grants.actions.withdraw')}
            </button>
          )}
          {inStock && g.valuation !== null && !g.expired && can(user, 'grants.sell') && (
            <button type="button" className="btn primary" onClick={() => setAction('sell')}>
              {t('grants.actions.sell')}
            </button>
          )}
        </div>
      </div>
      {inStock && g.valuation === null && <p className="notice">{t('grants.needsValuation')}</p>}
      {g.expired && <p className="notice">{t('grants.expiredNote')}</p>}
      <div className="boxes">
        <Box label={t('grants.fields.nominal')} value={money(g.nominalValue)} />
        <Box
          label={t('grants.fields.capital')}
          value={money(g.valuation)}
          note={d.valuedBy ? t('grants.valuedBy', { by: d.valuedBy }) : g.source === 'CommissionInKind' ? t('grants.capitalFromCommission') : undefined}
        />
        <Box
          label={t('grants.fields.market')}
          value={money(g.marketPrice)}
          note={g.expectedDifference !== null ? t('grants.expectedNote', { amount: formatMoney({ amount: g.expectedDifference, currency: g.currency }, i18n.language) }) : undefined}
        />
        {g.cashCost > 0 && <Box label={t('grants.fields.cashCost')} value={money(g.cashCost)} />}
      </div>
      <section className="card" aria-labelledby="g-terms">
        <h2 id="g-terms">{t('grants.terms')}</h2>
        <dl className="facts">
          {d.agreement && (
            <Fact
              label={t('grants.fields.agreement')}
              value={
                <>
                  {can(user, 'agreements.manage') ? <Link to={`/partners/${g.partnerId}`}>{g.partner}</Link> : g.partner} ·{' '}
                  {t('grants.agreementVersion', { version: d.agreement.version })}
                </>
              }
            />
          )}
          <Fact label={t('grants.fields.faculties')} value={g.faculties} />
          <Fact label={t('grants.fields.exceptions')} value={d.exceptions} />
          <Fact label={t('grants.fields.language')} value={g.language} />
          <Fact label={t('grants.fields.receivedOn')} value={date(g.receivedOn)} />
          <Fact label={t('grants.fields.validUntil')} value={date(g.validUntil)} />
          <Fact label={t('grants.fields.age')} value={t('grants.days', { count: g.ageDays })} />
          <Fact label={t('grants.fields.reference')} value={d.sourceReference} />
          <Fact label={t('grants.fields.legacyRef')} value={d.legacyRef && <bdi>{d.legacyRef}</bdi>} />
          <Fact label={t('grants.fields.note')} value={d.note} />
          {g.lossFloor !== null && (
            <Fact label={t('grants.fields.lossFloor')} value={<>{money(g.lossFloor)} · {d.lossApprovedBy} · {d.lossNote}</>} />
          )}
          {d.replacesId && (
            <Fact
              label={t('grants.replaces')}
              value={
                <>
                  <Link to={`/grants/${d.replacesId}`}>
                    <bdi>G-{g.replacesNumber}</bdi>
                  </Link>
                  {d.swapDifference !== null && <> · {t('grants.swapDifference')}: {money(d.swapDifference)}</>}
                </>
              }
            />
          )}
          {d.replacedById && (
            <Fact
              label={t('grants.replacedBy')}
              value={
                <Link to={`/grants/${d.replacedById}`}>
                  <bdi>G-{g.replacedByNumber}</bdi>
                </Link>
              }
            />
          )}
          {d.withdrawnFor && (
            <Fact label={t('grants.withdrawn')} value={`${t(`grants.withdrawals.${d.withdrawnFor}`)} · ${date(d.withdrawnOn)}`} />
          )}
        </dl>
      </section>
      <section className="card" aria-labelledby="g-sales">
        <h2 id="g-sales">{t('grants.sales')}</h2>
        {d.sales.length === 0 ? <p className="empty">{t('grants.noSales')}</p> : <SalesTable sales={d.sales} currency={g.currency} />}
        <p className="muted">{t('grants.resultNote')}</p>
      </section>
      <AttemptsCard d={d} />
      {action === 'terms' && <TermsDialog d={d} onClose={() => setAction(null)} />}
      {action === 'value' && (
        <AmountDialog
          title={t('grants.actions.value')}
          subtitle={t('grants.valueNote')}
          name="valuation"
          label={t('grants.fields.capital')}
          initial={g.valuation}
          action={valueGrant}
          toVars={(amount) => amount!}
          onClose={() => setAction(null)}
        />
      )}
      {action === 'market' && (
        <AmountDialog
          title={t('grants.actions.market')}
          subtitle={t('grants.marketNote')}
          name="price"
          label={t('grants.fields.market')}
          initial={g.marketPrice}
          optional
          action={market}
          toVars={(amount) => amount}
          onClose={() => setAction(null)}
        />
      )}
      {action === 'approve' && (
        <AmountDialog
          title={t('grants.actions.approveLoss')}
          subtitle={t('grants.approveNote', { capital: formatMoney({ amount: g.valuation ?? 0, currency: g.currency }, i18n.language) })}
          name="floor"
          max={g.valuation}
          label={t('grants.fields.lossFloor')}
          initial={g.lossFloor}
          noteLabel={t('grants.writtenApproval')}
          noteRequired
          action={approveLoss}
          toVars={(amount, note) => ({ floor: amount!, note })}
          onClose={() => setAction(null)}
        />
      )}
      {action === 'request' && (
        <AmountDialog
          title={t('grants.actions.requestLoss')}
          subtitle={t('grants.requestNote')}
          name="price"
          max={g.valuation}
          label={t('grants.sell.price')}
          initial={null}
          noteLabel={t('grants.fields.note')}
          action={requestLoss}
          toVars={(amount, note) => ({ price: amount!, note: note || null })}
          onClose={() => setAction(null)}
          done={t('grants.requested')}
        />
      )}
      {action === 'sell' && <SellDialog d={d} onClose={() => setAction(null)} />}
      {action === 'swap' && <SwapDialog d={d} onClose={() => setAction(null)} />}
      {action === 'withdraw' && <WithdrawDialog d={d} onClose={() => setAction(null)} />}
    </>
  )
}

function Box({ label, value, note }: { label: string; value: ReactNode; note?: string }) {
  return (
    <div className="box">
      <div className="lbl">{label}</div>
      <div className="val">{value}</div>
      {note && <p className="muted">{note}</p>}
    </div>
  )
}

function Fact({ label, value }: { label: string; value: ReactNode }) {
  if (value === null || value === undefined || value === '') return null
  return (
    <>
      <dt>{label}</dt>
      <dd>{value}</dd>
    </>
  )
}

function SalesTable({ sales, currency }: { sales: GrantSaleRow[]; currency: Currency }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const manages = can(state.user, 'grants.manage')
  const [tracking, setTracking] = useState<GrantSaleRow | null>(null)
  const [cancelling, setCancelling] = useState<GrantSaleRow | null>(null)
  const money = (amount: number) => <bdi>{formatMoney({ amount, currency }, i18n.language)}</bdi>
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('grants.sell.soldOn')}</th>
            <th>{t('grants.sell.buyer')}</th>
            <th>{t('grants.sell.kind')}</th>
            <th>{t('grants.sell.price')}</th>
            <th>{t('grants.fields.capital')}</th>
            <th>{t('grants.result')}</th>
            <th>{t('grants.issuance')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {sales.map((s) => (
            <tr key={s.id} className={s.status === 'Cancelled' ? 'muted' : undefined}>
              <td>{formatDate(s.soldOn, i18n.language, { withYear: true })}</td>
              <td>
                {s.buyerName || t(`grants.buyers.${s.buyer}`)}
                {s.student && <small className="muted"> · {s.student}</small>}
                <small className="muted"> · {t('grants.soldBy', { by: s.seller })}</small>
              </td>
              <td>
                {t(`grants.kinds.${s.kind}`)}
                {s.documentRef && <small className="muted"> · {s.documentRef}</small>}
                {s.owed !== null && s.owed > 0 && s.status === 'Active' && (
                  <small className="muted"> · {t('grants.owed')}: {money(s.owed)}</small>
                )}
              </td>
              <td>{money(s.price)}</td>
              <td>
                {money(s.capital)}
                {s.directCosts > 0 && <small className="muted"> + {money(s.directCosts)}</small>}
              </td>
              <td className={resultTone(s.result) === 'neg' ? 'loss' : resultTone(s.result) === 'pos' ? 'gain' : undefined}>
                {money(s.result)}
                {s.lossApproved && <small className="muted"> {t('grants.lossApproved')}</small>}
              </td>
              <td>
                {s.status === 'Cancelled' ? (
                  <>
                    <span className="pill rejected">{t(`grants.cancellations.${s.cancelledFor}`)}</span>
                    {!!s.refund && (
                      <small className="muted"> · {t('grants.refunded')}: {money(s.refund)}</small>
                    )}
                    {!!s.kept && (
                      <small className="muted"> · {t('grants.kept')}: {money(s.kept)}</small>
                    )}
                  </>
                ) : (
                  <>
                    {t(`grants.issuances.${s.issuance}`)}
                    {s.applicationCode && <small className="muted"> · {s.applicationCode}</small>}
                  </>
                )}
              </td>
              <td>
                {manages && s.status === 'Active' && (
                  <span className="inline-actions">
                    <button type="button" className="btn small" onClick={() => setTracking(s)}>
                      {t('grants.actions.track')}
                    </button>
                    <button type="button" className="btn small" onClick={() => setCancelling(s)}>
                      {t('grants.actions.cancelSale')}
                    </button>
                  </span>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {tracking && <TrackDialog sale={tracking} onClose={() => setTracking(null)} />}
      {cancelling && <CancelDialog sale={cancelling} onClose={() => setCancelling(null)} />}
    </div>
  )
}

/** One amount, and a note when the action takes one. With `max`, the grant's capital: a price above it needs no approval. */
function AmountDialog<TVars>({
  title,
  subtitle,
  name,
  max,
  label,
  initial,
  optional,
  noteLabel,
  noteRequired,
  action,
  toVars,
  onClose,
  done,
}: {
  title: string
  subtitle: string
  /** What the API calls the amount. */
  name: string
  max?: number | null
  label: string
  initial: number | null
  optional?: boolean
  noteLabel?: string
  noteRequired?: boolean
  action: { mutate: (vars: TVars, options: { onSuccess: () => void; onError: (e: unknown) => void }) => void; isPending: boolean }
  toVars: (amount: number | null, note: string) => TVars
  onClose: () => void
  done?: string
}) {
  const { t } = useTranslation()
  const [amount, setAmount] = useState(initial === null ? '' : String(initial))
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [sent, setSent] = useState(false)

  const value = parseAmount(amount)

  function check() {
    if (!amount.trim()) return {}
    return { [name]: value === null ? t('form.amount') : !!max && value > max && t('grants.errors.aboveCapital') }
  }

  function submit() {
    if (sent) return onClose()
    action.mutate(toVars(value, note.trim()), {
      onSuccess: () => (done ? setSent(true) : onClose()),
      onError: (e) => setProblem(grantProblem(e, t, max ? { [name]: t('grants.errors.aboveCapital') } : {})),
    })
  }

  return (
    <Dialog
      open
      title={title}
      subtitle={subtitle}
      submitLabel={sent ? t('grants.close') : t('common.save')}
      submitting={action.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {sent ? (
        <p className="notice">{done}</p>
      ) : (
        <>
          <label className="field">
            <span>{label}</span>
            <input name={name} inputMode="decimal" dir="ltr" required={!optional} value={amount} onChange={(e) => setAmount(e.target.value)} />
          </label>
          {noteLabel && (
            <label className="field">
              <span>{noteLabel}</span>
              <input name="note" maxLength={1000} required={noteRequired} value={note} onChange={(e) => setNote(e.target.value)} />
            </label>
          )}
        </>
      )}
    </Dialog>
  )
}

function TermsDialog({ d, onClose }: { d: GrantDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useGrantTerms(d.grant.id)
  const [draft, setDraft] = useState(() => termsDraft(d))
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('grants.actions.terms')}
      subtitle={t('grants.termsNote')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      check={() => termsCheck(draft, t)}
      problem={problem}
      onSubmit={() => save.mutate(termsBody(draft), { onSuccess: onClose, onError: (e) => setProblem(grantProblem(e, t)) })}
      onClose={onClose}
    >
      <TermsFields
        draft={draft}
        onChange={setDraft}
        universityId={d.grant.universityId}
        receivedOn={d.grant.receivedOn}
        partnerFixed={d.grant.source === 'Purchased' || d.grant.source === 'CommissionInKind'}
      />
    </Dialog>
  )
}

function SellDialog({ d, onClose }: { d: GrantDetail; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const sell = useSellGrant(d.grant.id)
  const [draft, setDraft] = useState<SaleDraft>(emptySale)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const capital = formatMoney({ amount: d.grant.valuation ?? 0, currency: d.grant.currency }, i18n.language)

  function submit() {
    const body = saleBody(draft)
    if (body) sell.mutate(body, { onSuccess: onClose, onError: (e) => setProblem(saleProblem(e, t, draft.kind)) })
  }

  return (
    <Dialog
      open
      title={t('grants.sell.title')}
      subtitle={t('grants.sell.capitalNote', { capital })}
      submitLabel={t('grants.actions.sell')}
      submitting={sell.isPending}
      check={() => saleCheck(draft, t)}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <SaleFields draft={draft} onChange={setDraft} currency={d.grant.currency} />
    </Dialog>
  )
}

function SwapDialog({ d, onClose }: { d: GrantDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const swap = useSwapGrant(d.grant.id)
  const universities = useUniversities()
  const [universityId, setUniversityId] = useState(d.grant.universityId)
  const [nominal, setNominal] = useState('')
  const [on, setOn] = useState(todayIso())
  const [validUntil, setValidUntil] = useState('')
  const [faculties, setFaculties] = useState('')
  const [exceptions, setExceptions] = useState('')
  const [allowed, setAllowed] = useState('')
  const [language, setLanguage] = useState(d.grant.language ?? '')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    const face = parseAmount(nominal)
    if (face === null) return
    swap.mutate(
      {
        universityId,
        nominalValue: face,
        on,
        validUntil: validUntil || null,
        faculties: faculties.trim() || null,
        exceptions: exceptions.trim() || null,
        language: language.trim() || null,
        note: note.trim(),
        allowedAttempts: allowed.trim() ? Number(allowed) : null,
      },
      { onSuccess: (r) => navigate(`/grants/${r.grant.id}`), onError: (e) => setProblem(grantProblem(e, t)) },
    )
  }

  return (
    <Dialog
      open
      title={t('grants.actions.swap')}
      subtitle={t('grants.swapNote')}
      submitLabel={t('common.save')}
      submitting={swap.isPending}
      check={() => ({ nominalValue: parseAmount(nominal) === null && t('form.amount'), ...termsCheck({ allowedAttempts: allowed }, t) })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('grants.fields.university')}</span>
        <select name="universityId" value={universityId} onChange={(e) => setUniversityId(e.target.value)}>
          {(universities.data ?? []).map((u) => (
            <option key={u.id} value={u.id}>
              {u.name}
            </option>
          ))}
        </select>
      </label>
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.fields.nominal')}</span>
          <input name="nominalValue" required inputMode="decimal" dir="ltr" value={nominal} onChange={(e) => setNominal(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('grants.swapOn')}</span>
          <input name="on" type="date" required min={d.grant.receivedOn} max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('grants.fields.validUntil')}</span>
          <input name="validUntil" type="date" min={on} value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('grants.fields.faculties')}</span>
        <input name="faculties" maxLength={500} value={faculties} onChange={(e) => setFaculties(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.fields.exceptions')}</span>
        <input name="exceptions" maxLength={500} value={exceptions} onChange={(e) => setExceptions(e.target.value)} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('grants.fields.language')}</span>
          <input name="language" maxLength={500} value={language} onChange={(e) => setLanguage(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('grants.fields.allowedAttempts')}</span>
          <input name="allowedAttempts" inputMode="numeric" dir="ltr" maxLength={3} value={allowed} onChange={(e) => setAllowed(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('grants.swapEvidence')}</span>
        <input name="note" required maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function WithdrawDialog({ d, onClose }: { d: GrantDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const withdraw = useWithdrawGrant(d.grant.id)
  const [reason, setReason] = useState<WithdrawalReason>(d.grant.expired ? 'Expired' : 'ReturnedToSource')
  const [on, setOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('grants.actions.withdraw')}
      subtitle={t('grants.withdrawNote')}
      submitLabel={t('common.save')}
      submitting={withdraw.isPending}
      problem={problem}
      onSubmit={() => withdraw.mutate({ reason, on, note: note.trim() || null }, { onSuccess: onClose, onError: (e) => setProblem(grantProblem(e, t)) })}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('grants.withdrawReason')}</span>
        <select name="reason" value={reason} onChange={(e) => setReason(e.target.value as WithdrawalReason)}>
          {withdrawals.map((w) => (
            <option key={w} value={w}>
              {t(`grants.withdrawals.${w}`)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('grants.swapOn')}</span>
        <input name="on" type="date" required min={d.grant.receivedOn} max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.fields.note')}</span>
        <input name="note" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function TrackDialog({ sale, onClose }: { sale: GrantSaleRow; onClose: () => void }) {
  const { t } = useTranslation()
  const track = useTrackSale()
  const [application, setApplication] = useState(sale.applicationCode ?? '')
  const [issuance, setIssuance] = useState<GrantIssuance>(sale.issuance)
  const [delivered, setDelivered] = useState(sale.deliveredOn ?? '')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('grants.actions.track')}
      subtitle={t('grants.trackNote')}
      submitLabel={t('common.save')}
      submitting={track.isPending}
      check={() => ({
        application: issuance === 'Issued' && !application.trim() && !sale.applicationCode && t('grants.errors.nameStudent'),
      })}
      problem={problem}
      onSubmit={() =>
        track.mutate(
          { id: sale.id, application: application.trim() || null, issuance, deliveredOn: delivered || null },
          { onSuccess: onClose, onError: (e) => setProblem(grantProblem(e, t, { sale: t('grants.errors.saleCancelled') })) },
        )
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('grants.sell.application')}</span>
        <input name="application" dir="ltr" maxLength={40} value={application} onChange={(e) => setApplication(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.issuance')}</span>
        <select name="issuance" value={issuance} onChange={(e) => setIssuance(e.target.value as GrantIssuance)}>
          {issuances
            .filter((i) => i !== 'Refused')
            .map((i) => (
              <option key={i} value={i}>
                {t(`grants.issuances.${i}`)}
              </option>
            ))}
        </select>
      </label>
      <label className="field">
        <span>{t('grants.deliveredOn')}</span>
        <input name="deliveredOn" type="date" min={sale.soldOn} max={todayIso()} value={delivered} onChange={(e) => setDelivered(e.target.value)} />
      </label>
    </Dialog>
  )
}

/**
 * Cancels a sale. What goes back to the buyer comes out of what the sale brought in and is said whenever something did:
 * zero when the company keeps it all. For a buyer the reader doesn't see, the API alone knows what came in.
 */
function CancelDialog({ sale, onClose }: { sale: GrantSaleRow; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const cancel = useCancelSale()
  const [reason, setReason] = useState<GrantSaleCancellation>('NotAdmitted')
  const [refund, setRefund] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  const received = sale.received
  const back = /^0(\.0{1,2})?$/.test(refund.trim()) ? 0 : parseAmount(refund)
  const money = (amount: number) => isolated(formatMoney({ amount, currency: sale.currency }, i18n.language))

  function submit() {
    cancel.mutate(
      { id: sale.id, reason, refund: received === 0 ? null : back, note: note.trim(), on: null },
      {
        onSuccess: onClose,
        onError: (e) => setProblem(grantProblem(e, t, { refund: t('grants.errors.refund'), sale: t('grants.errors.saleCancelled') })),
      },
    )
  }

  return (
    <Dialog
      open
      title={t('grants.actions.cancelSale')}
      subtitle={t('grants.cancelNote')}
      submitLabel={t('common.save')}
      submitting={cancel.isPending}
      check={() => ({
        refund: received !== 0 && !!refund.trim() && (back === null || (received !== null && back > received)) && t('grants.errors.refund'),
      })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('grants.cancelReason')}</span>
        <select name="reason" value={reason} onChange={(e) => setReason(e.target.value as GrantSaleCancellation)}>
          {cancellations.map((c) => (
            <option key={c} value={c}>
              {t(`grants.cancellations.${c}`)}
            </option>
          ))}
        </select>
      </label>
      {received === 0 ? (
        <p className="muted">{t('grants.nothingReceived')}</p>
      ) : (
        <label className="field">
          <span>{t('grants.refund')}</span>
          <input name="refund" inputMode="decimal" dir="ltr" required={received !== null} value={refund} onChange={(e) => setRefund(e.target.value)} />
          {received !== null && (
            <small className="muted">
              {t('grants.refundNote', { received: money(received) })}
              {back !== null && back <= received && <> {t('grants.keeps', { amount: money(received - back) })}</>}
            </small>
          )}
        </label>
      )}
      <label className="field">
        <span>{t('grants.fields.note')}</span>
        <input name="note" required maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
