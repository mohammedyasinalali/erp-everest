import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount } from '../../lib/format'
import { useAllocate, useCancelObligation, useObligation, useReverseAllocation } from '../../treasury/api'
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
  const [error, setError] = useState<string | null>(null)
  const canAllocate = record && o.status === 'Open' && (view.cashSources.length > 0 || view.counterparts.length > 0)

  function decide() {
    if (!asking || !reason.trim()) return
    const done = { onSuccess: () => setAsking(null), onError: (e: Error) => setError(errorText(t, e, o.currency, lang)) }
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
          {supervise && o.status !== 'Cancelled' && o.settled === 0 && !o.isCommission && (
            <button type="button" className="btn" onClick={() => { setReason(''); setError(null); setAsking({ action: 'cancel' }) }}>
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
            {o.partyId && <Link to={`/agents/${o.partyId}`}>{t('treasury.obligations.commissionLink')}</Link>}
          </p>
        )}
        {o.cancelReason && <p className="notice">{t('treasury.obligations.cancelled', { reason: o.cancelReason })}</p>}
        {o.createdBy && <small className="muted">{o.createdBy}</small>}
      </section>

      <section className="card" aria-labelledby="ob-allocations">
        <h2 id="ob-allocations">{t('treasury.allocations.title')}</h2>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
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
                        <button type="button" className="btn small" onClick={() => { setReason(''); setError(null); setAsking({ action: 'reverse', row: a }) }}>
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
        onClose={() => setAsking(null)}
        onSubmit={decide}
      >
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <label className="field">
          <span>{t('treasury.actions.reason')}</span>
          <input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </label>
      </Dialog>
    </>
  )
}

function errorText(t: TFunction, e: unknown, currency: ObligationView['obligation']['currency'], lang: string) {
  if (!(e instanceof ApiError)) return t('common.saveError')
  const available = Number(e.details?.available)
  if (e.code === 'exceeds' && Number.isFinite(available)) return t('treasury.allocations.exceeds', { money: formatMoney({ amount: available, currency }, lang) })
  if (e.code && ['period_closed', 'backdate_not_allowed', 'future_date'].includes(e.code)) return t(`treasury.errors.${e.code}`)
  if (e.code && ['commission_held', 'commission_payout', 'commission_debt'].includes(e.code)) return t(`treasury.errors.${e.code}`)
  if (e.code === 'cannot_cancel') return t('treasury.obligations.cannotCancel')
  if (Object.keys(e.errors)[0] === 'file') return t('treasury.allocations.authorizationNeeded')
  return t('common.saveError')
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
  const [error, setError] = useState<string | null>(null)

  const counterpart = source.startsWith('o:') ? view.counterparts.find((c) => c.id === source.slice(2)) : undefined
  const cash = source.startsWith('m:') ? view.cashSources.find((c) => c.id === source.slice(2)) : undefined
  const settlement = counterpart !== undefined && !sameParty(counterpart, o)
  const most = Math.min(o.balance, counterpart?.balance ?? cash?.left ?? o.balance)

  function submit() {
    const value = parseAmount(amount)
    if (!source || value === null || !(value > 0)) {
      setError(t('treasury.allocations.incomplete'))
      return
    }
    if (value > most) {
      setError(t('treasury.allocations.exceeds', { money: money(most) }))
      return
    }
    if (settlement && !file) {
      setError(t('treasury.allocations.authorizationNeeded'))
      return
    }
    setError(null)
    const form = new FormData()
    form.append('targetId', o.id)
    form.append(cash ? 'movementId' : 'sourceId', source.slice(2))
    form.append('amount', String(value))
    form.append('on', on)
    if (note.trim()) form.append('note', note.trim())
    if (settlement && file) form.append('file', file)
    allocate.mutate(form, { onSuccess: onClose, onError: (e) => setError(errorText(t, e, o.currency, lang)) })
  }

  return (
    <Dialog
      open
      title={t('treasury.allocations.add')}
      subtitle={t('treasury.allocations.addNote', { money: money(o.balance) })}
      submitLabel={t('treasury.allocations.save')}
      submitting={allocate.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('treasury.allocations.from')}</span>
        <select value={source} onChange={(e) => setSource(e.target.value)}>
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
          <input inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.record.on')}</span>
          <input type="date" value={on} max={view.today} disabled={!canBackdate} onChange={(e) => setOn(e.target.value)} />
        </label>
      </div>
      <small className="muted">{t('treasury.allocations.most', { money: money(most) })}</small>
      <label className="field">
        <span>{t('treasury.record.description')}</span>
        <input value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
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
