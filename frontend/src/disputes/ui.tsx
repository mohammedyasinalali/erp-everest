import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../components/Dialog'
import { formatDate } from '../lib/format'
import { useResolveDispute } from './api'
import { disputeError } from './text'
import type { DisputeView } from './types'

/** Each claim with its first-papers day; the rule's pick and the decision are marked. */
export function ClaimsTable({ dispute: d }: { dispute: DisputeView }) {
  const { t, i18n } = useTranslation()
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('disputes.claimant')}</th>
            <th>{t('disputes.kind')}</th>
            <th>{t('disputes.submittedOn')}</th>
            <th>{t('disputes.evidence')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {d.claims.map((c) => (
            <tr key={c.id}>
              <td>
                <bdi>{c.claimant.name}</bdi>
                {c.isIncumbent && <span className="muted"> · {t('disputes.onRecord')}</span>}
              </td>
              <td>{t(`disputes.kinds.${c.kind}`)}</td>
              <td>{formatDate(c.submittedOn, i18n.language, { withYear: true })}</td>
              <td dir="auto">{c.evidence ?? '—'}</td>
              <td>
                {d.winnerClaimId === c.id ? (
                  <span className="pill ok">{t('disputes.winner')}</span>
                ) : d.status === 'Open' && d.suggestedClaimId === c.id ? (
                  <span className="pill info">{t('disputes.suggested')}</span>
                ) : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** The rule behind the suggestion: the university's protection, or none. */
export function ProtectionNote({ dispute: d }: { dispute: DisputeView }) {
  const { t } = useTranslation()
  return (
    <p className="muted">
      {d.protectionDays ? t('disputes.protection', { count: d.protectionDays }) : t('disputes.noProtection')}
    </p>
  )
}

/** Picks the winning claim, the rule's pick first, with the reason. */
export function ResolveDialog({ dispute, onClose }: { dispute: DisputeView | null; onClose: () => void }) {
  const { t } = useTranslation()
  const resolve = useResolveDispute()
  const [winner, setWinner] = useState('')
  const [decision, setDecision] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState<DisputeView | null>(null)

  if (dispute !== shown) {
    setShown(dispute)
    if (dispute) {
      setWinner(dispute.suggestedClaimId)
      setDecision('')
      setError(null)
    }
  }

  function submit() {
    if (!dispute) return
    if (!decision.trim()) return setError(t('disputes.decisionRequired'))
    resolve.mutate(
      { id: dispute.id, winnerClaimId: winner, decision: decision.trim() },
      { onSuccess: onClose, onError: (err) => setError(disputeError(err, t)) },
    )
  }

  return (
    <Dialog
      open={dispute !== null}
      title={t('disputes.resolveTitle')}
      submitLabel={t('disputes.resolve')}
      submitting={resolve.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {dispute && (
        <fieldset className="field">
          <legend>{t('disputes.winnerLabel')}</legend>
          <div className="checks stack">
            {dispute.claims.map((c) => (
              <label key={c.id}>
                <input type="radio" name="winner" value={c.id} checked={winner === c.id} onChange={() => setWinner(c.id)} />
                <span>
                  <bdi>{c.claimant.name}</bdi>
                  {c.id === dispute.suggestedClaimId && <span className="muted"> · {t('disputes.suggested')}</span>}
                </span>
              </label>
            ))}
          </div>
        </fieldset>
      )}
      <label className="field">
        <span>{t('disputes.decision')}</span>
        <textarea required dir="auto" maxLength={1000} rows={3} value={decision} onChange={(e) => setDecision(e.target.value)} />
      </label>
      <p className="muted">{t('disputes.resolveHint')}</p>
    </Dialog>
  )
}
