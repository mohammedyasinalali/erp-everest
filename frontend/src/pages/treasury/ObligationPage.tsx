import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount } from '../../lib/format'
import { fileProblem } from '../../lib/uploads'
import { useAllocate, useCancelObligation, useObligation, useReverseAllocation } from '../../treasury/api'
import { treasuryRefusal } from '../../treasury/refusal'
import { sameParty, type AllocationRow, type ObligationView } from '../../treasury/types'
import NotFoundPage from '../NotFoundPage'

/** One obligation or advance: what's left, every allocation that settled it, and settling more of it (R07-03, R07-04). */
export default function ObligationPage() {
  const { id = '' } = useParams()
  const query = useObligation(id)
  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />
  return <QueryState query={query}>{(view) => <Obligation view={view} />}</QueryState>
}

function Obligation({ view }: { view: ObligationView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const user = state.user
  const o = view.obligation
  const record = can(user, 'treasury.record')
  const supervise = can(user, 'treasury.supervise')
  const money = (amount: number) => formatMoney({ amount, currency: o.currency }, lang)
  const [allocating, setAllocating] = useState(false)
  const [asking, setAsking] = useState<{ action: 'cancel' } | { action: 'reverse'; row: AllocationRow } | null>(null)
  const [reason, setReason] = useState('')
  const cancel = useCancelObligation()
  const reverse = useReverseAllocation()
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const canAllocate = record && o.status === 'Open' && (view.cashSources.length > 0 || view.counterparts.length > 0)

  function decide() {
    if (!asking) return
    setProblem(null)
    const done = {
      onSuccess: () => setAsking(null),
      onError: (e: Error) =>
        setProblem(e instanceof ApiError && e.code === 'cannot_cancel' ? { text: t('treasury.obligations.cannotCancel') } : treasuryRefusal(e, t)),
    }
    if (asking.action === 'cancel') cancel.mutate({ id: o.id, reason: reason.trim() }, done)
    else reverse.mutate({ id: asking.row.id, reason: reason.trim() }, done)
  }

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/treasury">{t('treasury.title')}</Link>
        <span aria-hidden="true">›</span>
        <Link to="/treasury/obligations">{t('treasury.obligations.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{o.partyName}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{o.partyName}</h1>
          <p>
            {t(`treasury.partyKinds.${o.partyKind}`)} · {t(`treasury.directions.${o.direction}`)} · {t(`treasury.obligationKinds.${o.kind}`)}
            {o.legacyRef && ` · ${t('treasury.location.legacy', { ref: o.legacyRef })}`}
          </p>
        </div>
        <div className="actions">
          {supervise && o.status !== 'Cancelled' && o.settled === 0 && !o.isCommission && !o.isPayroll && (
            <button type="button" className="btn" onClick={() => { setReason(''); setProblem(null); setAsking({ action: 'cancel' }) }}>
              {t('treasury.obligations.cancel')}
            </button>
          )}
          {canAllocate && (
            <button type="button" className="btn primary" onClick={() => setAllocating(true)}>
              {t('treasury.allocations.add')}
            </button>
          )}
        </div>
      </div>

      <div className="boxes">
        <StatBox label={t('treasury.obligations.amount')} value={money(o.amount)} note={<small className="muted">{formatDate(o.openedOn, lang, { withYear: true })}</small>} />
        <StatBox label={t('treasury.obligations.settled')} value={money(o.settled)} />
        <StatBox
          label={t('treasury.obligations.left')}
          value={money(o.balance)}
          alert={o.daysOverdue !== null}
          note={
            <small className="muted">
              {t(`treasury.obligationStatuses.${o.status}`)}
              {o.dueOn && ` · ${t('treasury.obligations.due', { date: formatDate(o.dueOn, lang, { withYear: true }) })}`}
              {o.daysOverdue !== null && ` · ${t('treasury.obligations.overdue', { count: o.daysOverdue })}`}
            </small>
          }
        />
      </div>

      <section className="card" aria-labelledby="ob-about">
        <h2 id="ob-about">{t('treasury.obligations.reason')}</h2>
        <p>{o.originKind === 'PersonalFunding' ? `${t('treasury.kinds.PersonalFunding')} · ${o.reason}` : o.reason}</p>
        {o.originKind && <p className="muted">{t('treasury.obligations.openedBy', { kind: t(`treasury.kinds.${o.originKind}`) })}</p>}
        {o.isCommission && (
          <p className="muted">
            {t('treasury.obligations.commission')}{' '}
            {o.partyId && view.canOpenAgent && <Link to={`/agents/${o.partyId}`}>{t('treasury.obligations.commissionLink')}</Link>}
          </p>
        )}
        {view.commissionsWithheld && !o.isCommission && <p className="muted">{t('treasury.obligations.commissionsWithheld')}</p>}
        {o.isPayroll && (
          <p className="muted">
            {t('treasury.obligations.payroll')}{' '}
            {o.payslipId && can(user, 'payroll.manage') && <Link to={`/payroll/payslips/${o.payslipId}`}>{t('treasury.obligations.payrollLink')}</Link>}
          </p>
        )}
        {o.cancelReason && <p className="notice">{t('treasury.obligations.cancelled', { reason: o.cancelReason })}</p>}
        {o.createdBy && <small className="muted">{o.createdBy}</small>}
      </section>

      <section className="card" aria-labelledby="ob-allocations">
        <h2 id="ob-allocations">{t('treasury.allocations.title')}</h2>
        {view.allocations.length === 0 ? (
          <p className="empty">{t('treasury.allocations.none')}</p>
        ) : (
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('treasury.movements.day')}</th>
                  <th>{t('treasury.allocations.how')}</th>
                  <th>{t('treasury.movements.amount')}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {view.allocations.map((a) => (
                  <tr key={a.id} className={a.reversedAt ? 'muted' : undefined}>
                    <td>{formatDate(a.on, lang, { withYear: true })}</td>
                    <td>
                      <strong>{t(`treasury.allocationKinds.${a.kind}`)}</strong>
                      <div>
                        <small className="muted">
                          {a.movementKind
                            ? `${t(`treasury.kinds.${a.movementKind}`)}${a.movementLocation ? ` · ${a.movementLocation}` : ''}`
                            : a.otherId && <Link to={`/treasury/obligations/${a.otherId}`}>{a.otherParty}</Link>}
                          {a.by && ` · ${a.by}`}
                        </small>
                      </div>
                      {a.note && <div><small className="muted">{a.note}</small></div>}
                      {a.authorizationFileId && (
                        <a href={`/api/files/${a.authorizationFileId}`} target="_blank" rel="noreferrer">
                          {t('treasury.allocations.authorization')}
                        </a>
                      )}
                      {a.reversedAt && (
                        <div>
                          <small className="pill muted">{t('treasury.allocations.reversed', { reason: a.reverseReason ?? '' })}</small>
                        </div>
                      )}
                    </td>
                    <td dir="ltr">{money(a.amount)}</td>
                    <td>
                      {supervise && !a.reversedAt && (
                        <button type="button" className="btn small" onClick={() => { setReason(''); setProblem(null); setAsking({ action: 'reverse', row: a }) }}>
                          {t('treasury.actions.reverse')}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {allocating && <AllocateDialog view={view} onClose={() => setAllocating(false)} canBackdate={supervise} />}
      <Dialog
        open={asking !== null}
        title={asking?.action === 'cancel' ? t('treasury.obligations.cancel') : t('treasury.allocations.reverseTitle')}
        submitLabel={asking?.action === 'cancel' ? t('treasury.obligations.cancel') : t('treasury.actions.reverse')}
        danger
        submitting={cancel.isPending || reverse.isPending}
        problem={problem}
        onClose={() => setAsking(null)}
        onSubmit={decide}
      >
        <label className="field">
          <span>{t('treasury.actions.reason')}</span>
          <input name="reason" required value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </label>
      </Dialog>
    </>
  )
}

/**
 * Settles part of the obligation: from a posted receipt or payment, or against one owed the other way. With the same
 * party it's an offset; with anyone else it's a settlement between two parties, which needs their signed authorization.
 */
function AllocateDialog({ view, onClose, canBackdate }: { view: ObligationView; onClose: () => void; canBackdate: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const o = view.obligation
  const allocate = useAllocate()
  const money = (amount: number) => formatMoney({ amount, currency: o.currency }, lang)
  const [source, setSource] = useState(
    view.counterparts.find((c) => sameParty(c, o)) ? `o:${view.counterparts.find((c) => sameParty(c, o))!.id}`
      : view.cashSources[0] ? `m:${view.cashSources[0].id}` : view.counterparts[0] ? `o:${view.counterparts[0].id}` : '',
  )
  const [amount, setAmount] = useState('')
  const [on, setOn] = useState(view.today)
  const [note, setNote] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)

  const counterpart = source.startsWith('o:') ? view.counterparts.find((c) => c.id === source.slice(2)) : undefined
  const cash = source.startsWith('m:') ? view.cashSources.find((c) => c.id === source.slice(2)) : undefined
  const settlement = counterpart !== undefined && !sameParty(counterpart, o)
  const most = Math.min(o.balance, counterpart?.balance ?? cash?.left ?? o.balance)
  // Not before either side existed.
  const from = [o.openedOn, counterpart?.openedOn ?? cash?.operationOn ?? ''].sort()[1]

  function check() {
    const value = parseAmount(amount)
    return {
      amount: value === null ? t('form.amount') : value > most && t('treasury.allocations.exceeds', { money: money(most) }),
      file: settlement && (file ? fileProblem(file, t) : t('treasury.allocations.authorizationNeeded')),
    }
  }

  function submit() {
    setProblem(null)
    const form = new FormData()
    form.append('targetId', o.id)
    form.append(cash ? 'movementId' : 'sourceId', source.slice(2))
    form.append('amount', String(parseAmount(amount)))
    form.append('on', on)
    if (note.trim()) form.append('note', note.trim())
    if (settlement && file) form.append('file', file)
    allocate.mutate(form, {
      onSuccess: onClose,
      onError: (e) => {
        const available = e instanceof ApiError && e.code === 'exceeds' ? Number(e.details?.available) : NaN
        if (Number.isFinite(available)) return setProblem({ fields: { amount: t('treasury.allocations.exceeds', { money: money(available) }) } })
        const gone = t('treasury.allocations.sourceGone')
        if (e instanceof ApiError && e.code === 'reversed') return setProblem({ fields: { movementId: gone } })
        setProblem(treasuryRefusal(e, t, { movementId: gone, sourceId: gone, file: t('documents.badFile') }, canBackdate && 'on'))
      },
    })
  }

  return (
    <Dialog
      open
      title={t('treasury.allocations.add')}
      subtitle={t('treasury.allocations.addNote', { money: money(o.balance) })}
      submitLabel={t('treasury.allocations.save')}
      submitting={allocate.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('treasury.allocations.from')}</span>
        <select name={cash ? 'movementId' : 'sourceId'} required value={source} onChange={(e) => setSource(e.target.value)}>
          {view.cashSources.length > 0 && (
            <optgroup label={t('treasury.allocationKinds.Cash')}>
              {view.cashSources.map((c) => (
                <option key={c.id} value={`m:${c.id}`}>
                  {`${formatDate(c.operationOn, lang)} · ${t(`treasury.kinds.${c.kind}`)} · ${c.location ?? ''}${c.counterparty ? ` · ${c.counterparty}` : ''} · ${t('treasury.allocations.leftOf', { money: money(c.left) })}`}
                </option>
              ))}
            </optgroup>
          )}
          {view.counterparts.length > 0 && (
            <optgroup label={t('treasury.allocations.against')}>
              {view.counterparts.map((c) => (
                <option key={c.id} value={`o:${c.id}`}>
                  {`${c.partyName} · ${t(`treasury.obligationKinds.${c.kind}`)} · ${t('treasury.allocations.leftOf', { money: money(c.balance) })}`}
                </option>
              ))}
            </optgroup>
          )}
        </select>
      </label>
      {counterpart && (
        <p className="muted">{settlement ? t('treasury.allocations.settlementNote') : t('treasury.allocations.offsetNote')}</p>
      )}
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.allocations.amountIn', { currency: o.currency })}</span>
          <input name="amount" required inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        {canBackdate ? (
          <label className="field">
            <span>{t('treasury.record.on')}</span>
            <input name="on" type="date" required value={on} min={from} max={view.today} onChange={(e) => setOn(e.target.value)} />
          </label>
        ) : (
          <div className="field">
            <span>{t('treasury.record.on')}</span>
            <p className="field-text">{formatDate(on, i18n.language, { withYear: true })}</p>
          </div>
        )}
      </div>
      <small className="muted">{t('treasury.allocations.most', { money: money(most) })}</small>
      <label className="field">
        <span>{t('treasury.record.description')}</span>
        <input name="note" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
      </label>
      {settlement && (
        <div className="field">
          <span>{t('treasury.allocations.authorization')}</span>
          <FileDrop file={file} onChange={setFile} />
        </div>
      )}
    </Dialog>
  )
}
