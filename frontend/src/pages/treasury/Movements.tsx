import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { formatDate, formatMoney, isolated } from '../../lib/format'
import { useAttachEvidence, useMovementAction, type MovementAction } from '../../treasury/api'
import { treasuryRefusal } from '../../treasury/refusal'
import type { MovementRow } from '../../treasury/types'
import ObligationDialog from './ObligationDialog'

const pill: Record<MovementRow['status'], string> = {
  InTransit: 'pill warn',
  AwaitingApproval: 'pill warn',
  Posted: 'pill ok',
  Cancelled: 'pill muted',
}

export interface MovementRights {
  /** The user holds these locations: they confirm or refuse what's sent there. */
  holds: string[]
  me: string
  supervise: boolean
  record: boolean
}

/**
 * A list of movements with what the user may do on each: confirm, refuse, approve, reverse, attach proof, and open
 * an advance or a debt from a posted payment or receipt (R07-04).
 */
export default function Movements({ rows, rights, empty, today }: { rows: MovementRow[]; rights: MovementRights; empty: string; today?: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const act = useMovementAction()
  const refuse = useMovementAction()
  const attach = useAttachEvidence()
  const [asking, setAsking] = useState<{ row: MovementRow; action: MovementAction } | null>(null)
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [opening, setOpening] = useState<MovementRow | null>(null)

  if (rows.length === 0) return <p className="empty">{empty}</p>

  const actions = (m: MovementRow): MovementAction[] => {
    const receiver = m.toId !== null && rights.holds.includes(m.toId)
    if (m.status === 'InTransit') {
      const list: MovementAction[] = []
      if (receiver || rights.supervise) list.push('confirm')
      if (receiver || rights.supervise || m.recordedById === rights.me) list.push('decline')
      return list
    }
    // Someone else approves the money a person put in themselves.
    if (m.status === 'AwaitingApproval') {
      if (!rights.supervise) return []
      return m.recordedById === rights.me ? ['decline'] : ['approve', 'decline']
    }
    if (m.status === 'Posted' && m.kind !== 'Reversal' && !m.reversedById && rights.supervise) return ['reverse']
    return []
  }

  return (
    <>
      <div className="table-wrap">
        <table className="data">
          <thead>
            <tr>
              <th>{t('treasury.movements.day')}</th>
              <th>{t('treasury.movements.what')}</th>
              <th>{t('treasury.movements.amount')}</th>
              <th>{t('treasury.movements.status')}</th>
              <th>{t('treasury.movements.proof')}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {rows.map((m) => (
              <tr key={m.id}>
                <td>{formatDate(m.operationOn, lang, { withYear: true })}</td>
                <td>
                  <strong>{t(`treasury.kinds.${m.kind}`)}</strong>
                  <div>
                    <small className="muted">
                      {[m.from, m.to].filter(Boolean).join(' → ')}
                      {m.counterparty && ` · ${m.counterparty}`}
                      {m.actualRecipient && ` · ${t('treasury.movements.takenBy', { name: m.actualRecipient })}`}
                    </small>
                  </div>
                  {m.description && (
                    <div>
                      <small className="muted">{m.description}</small>
                    </div>
                  )}
                </td>
                <td dir="ltr">
                  {formatMoney({ amount: m.amount, currency: m.currency }, lang)}
                  {m.toAmount !== null && m.toCurrency && ` → ${formatMoney({ amount: m.toAmount, currency: m.toCurrency }, lang)}`}
                  {m.currency !== 'USD' && (
                    <div>
                      <small className="muted">≈ {formatMoney({ amount: m.usdEquivalent, currency: 'USD' }, lang)}</small>
                    </div>
                  )}
                  {m.free != null && m.free < m.amount && (
                    <div dir="auto">
                      <small className="muted">
                        {t('treasury.movements.free', { amount: isolated(formatMoney({ amount: m.free, currency: m.currency }, lang)) })}
                      </small>
                    </div>
                  )}
                </td>
                <td>
                  <span className={pill[m.status]}>{t(`treasury.statuses.${m.status}`)}</span>
                  {m.reversedById && <div><small className="muted">{t('treasury.movements.reversed')}</small></div>}
                  {m.declineReason && <div><small className="muted">{m.declineReason}</small></div>}
                </td>
                <td>
                  {m.evidenceFileId ? (
                    <a href={`/api/files/${m.evidenceFileId}`} target="_blank" rel="noreferrer">
                      {t('treasury.movements.open')}
                    </a>
                  ) : m.needsEvidence ? (
                    <>
                      <span className="pill warn">{t('treasury.movements.noProof')}</span>
                      {m.exceptionReason && <div><small className="muted">{m.exceptionReason}</small></div>}
                      {rights.record && (
                        <label className="btn small">
                          {t('treasury.movements.attach')}
                          <input
                            type="file"
                            hidden
                            aria-label={t('treasury.movements.attach')}
                            onChange={(e) => {
                              const file = e.target.files?.[0]
                              if (file) attach.mutate({ id: m.id, file })
                            }}
                          />
                        </label>
                      )}
                    </>
                  ) : null}
                </td>
                <td>
                  <div className="actions">
                    {today && rights.record && m.status === 'Posted' && !m.reversedById && !m.costCentreId && (m.kind === 'Payment' || m.kind === 'Receipt') && (
                      <button type="button" className="btn small" onClick={() => setOpening(m)}>
                        {t('treasury.obligations.open')}
                      </button>
                    )}
                    {actions(m).map((a) =>
                      a === 'confirm' || a === 'approve' ? (
                        <button key={a} type="button" className="btn small primary" disabled={act.isPending}
                          onClick={() => act.mutate({ id: m.id, action: a })}>
                          {t(`treasury.actions.${a}`)}
                        </button>
                      ) : (
                        <button key={a} type="button" className="btn small"
                          onClick={() => { setReason(''); setProblem(null); setAsking({ row: m, action: a }) }}>
                          {t(`treasury.actions.${a}`)}
                        </button>
                      ),
                    )}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {act.isError && (
        <p className="notice" role="alert">
          {t('common.saveError')}
        </p>
      )}
      <Dialog
        open={asking !== null}
        title={asking ? t(`treasury.actions.${asking.action}Title`) : ''}
        submitLabel={asking ? t(`treasury.actions.${asking.action}`) : ''}
        danger
        submitting={refuse.isPending}
        problem={problem}
        onClose={() => setAsking(null)}
        onSubmit={() => {
          if (!asking) return
          setProblem(null)
          refuse.mutate(
            { id: asking.row.id, action: asking.action, reason: reason.trim() },
            { onSuccess: () => setAsking(null), onError: (e) => setProblem(treasuryRefusal(e, t)) },
          )
        }}
      >
        <label className="field">
          <span>{t('treasury.actions.reason')}</span>
          <input name="reason" required value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </label>
        {asking?.action === 'reverse' && <small className="muted">{t('treasury.actions.reverseNote')}</small>}
      </Dialog>
      {opening && today && (
        <ObligationDialog open onClose={() => setOpening(null)} today={today} canBackdate={rights.supervise} origin={opening}
          originLeft={opening.free ?? opening.amount} />
      )}
    </>
  )
}
