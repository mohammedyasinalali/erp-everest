import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useOwnerOptions, useRequestTransfer, useReviewTransfer } from '../../agents/api'
import type { AgentProfile } from '../../agents/types'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { formatDate } from '../../lib/format'

/**
 * Who is responsible for the agent's account, every earlier owner with their period, and moving it to
 * someone else (R03-04): the department manager asks, the deputy or CEO approves.
 */
export default function AgentOwnerCard({ agent }: { agent: AgentProfile }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [asking, setAsking] = useState(false)
  const [reviewing, setReviewing] = useState<'approve' | 'reject' | null>(null)
  const pending = agent.pendingTransfer
  const owners = agent.owners ?? []
  const date = (d: string) => formatDate(d, lang, { withYear: true })

  return (
    <section className="card" aria-labelledby="agent-owner">
      <div className="pane-head">
        <h2 id="agent-owner">{t('agents.owner.title')}</h2>
        {agent.canTransfer && !pending && (
          <button type="button" className="btn sm" onClick={() => setAsking(true)}>
            {t('agents.owner.transfer')}
          </button>
        )}
      </div>
      <p>
        <b>{agent.owner?.name ?? t('agents.owner.nobody')}</b>
        {agent.portfolio && <span className="pill muted"> {t(`agents.owner.portfolios.${agent.portfolio}`)}</span>}
      </p>

      {pending && (
        <div className="notice" role="status">
          <p>
            {t('agents.owner.pending', {
              from: pending.from?.name ?? t('agents.owner.nobody'),
              to: pending.to.name,
              name: pending.requestedBy,
              date: date(pending.requestedAt),
            })}
          </p>
          <p>
            {t('agents.owner.reason')}: {pending.reason} · {t('agents.owner.appliesFrom', { year: pending.appliesFromYear })}
          </p>
          {agent.canApproveTransfer && (
            <div className="actions" style={{ justifyContent: 'flex-start' }}>
              <button type="button" className="btn primary sm" onClick={() => setReviewing('approve')}>
                {t('agents.owner.approve')}
              </button>
              <button type="button" className="btn sm" onClick={() => setReviewing('reject')}>
                {t('agents.owner.reject')}
              </button>
            </div>
          )}
        </div>
      )}

      {owners.length > 1 && (
        <>
          <h3>{t('agents.owner.history')}</h3>
          <ol className="history">
            {owners.map((o) => (
              <li key={`${o.owner.id}-${o.startedAt}`}>
                <b>{o.owner.name}</b>{' '}
                <small className="muted">
                  {o.endedAt
                    ? t('agents.owner.period', { from: date(o.startedAt), to: date(o.endedAt) })
                    : t('agents.owner.since', { from: date(o.startedAt) })}
                  {o.reason && ` · ${t('agents.owner.appliesFrom', { year: o.appliesFromYear })}`}
                  {o.approvedBy && o.reason && ` · ${t('agents.owner.approvedBy', { name: o.approvedBy })}`}
                </small>
                {o.reason && <p className="note">{o.reason}</p>}
              </li>
            ))}
          </ol>
        </>
      )}

      <TransferDialog agent={agent} open={asking} onClose={() => setAsking(false)} />
      <ReviewDialog agent={agent} action={reviewing} onClose={() => setReviewing(null)} />
    </section>
  )
}

function TransferDialog({ agent, open, onClose }: { agent: AgentProfile; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const [year] = useState(() => new Date().getFullYear())
  const owners = useOwnerOptions(open)
  const request = useRequestTransfer(agent.id)
  const [to, setTo] = useState('')
  const [reason, setReason] = useState('')
  const [appliesFrom, setAppliesFrom] = useState(year)
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setTo('')
      setReason('')
      setAppliesFrom(year)
      setError(null)
    }
  }

  function submit() {
    if (!to) return setError(t('agents.owner.pickOwner'))
    if (!reason.trim()) return setError(t('agents.owner.reasonRequired'))
    request.mutate(
      { toOwnerId: to, reason: reason.trim(), appliesFromYear: appliesFrom },
      {
        onSuccess: onClose,
        onError: (err) =>
          setError(
            err instanceof ApiError && err.code === 'transfer_pending'
              ? t('agents.owner.alreadyPending')
              : err instanceof ApiError && err.status === 400
                ? t('agents.form.invalid')
                : t('common.saveError'),
          ),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('agents.owner.transferTitle', { name: agent.fullName })}
      subtitle={agent.canApproveTransfer ? t('agents.owner.transferNow') : t('agents.owner.transferHint')}
      submitLabel={agent.canApproveTransfer ? t('agents.owner.transfer') : t('agents.owner.send')}
      submitting={request.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('agents.owner.newOwner')}</span>
        <select value={to} onChange={(e) => setTo(e.target.value)}>
          <option value="">{t('agents.owner.choose')}</option>
          {(owners.data ?? [])
            .filter((o) => o.id !== agent.owner?.id)
            .map((o) => (
              <option key={o.id} value={o.id}>
                {o.name}
              </option>
            ))}
        </select>
      </label>
      <label className="field">
        <span>{t('agents.owner.reason')}</span>
        <textarea rows={3} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('agents.owner.appliesFromLabel')}</span>
        <select value={appliesFrom} onChange={(e) => setAppliesFrom(Number(e.target.value))}>
          {[year - 1, year, year + 1].map((y) => (
            <option key={y} value={y}>
              {y}
            </option>
          ))}
        </select>
        <small className="muted">{t('agents.owner.appliesFromHint')}</small>
      </label>
    </Dialog>
  )
}

function ReviewDialog({ agent, action, onClose }: { agent: AgentProfile; action: 'approve' | 'reject' | null; onClose: () => void }) {
  const { t } = useTranslation()
  const review = useReviewTransfer(agent.id)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState(action)
  if (action !== shown) {
    setShown(action)
    setNote('')
    setError(null)
  }
  const pending = agent.pendingTransfer

  return (
    <Dialog
      open={action !== null && pending !== null}
      title={action === 'approve' ? t('agents.owner.approve') : t('agents.owner.reject')}
      subtitle={pending ? t('agents.owner.fromTo', { from: pending.from?.name ?? t('agents.owner.nobody'), to: pending.to.name }) : undefined}
      submitLabel={action === 'approve' ? t('agents.owner.approve') : t('agents.owner.reject')}
      danger={action === 'reject'}
      submitting={review.isPending}
      onSubmit={() =>
        pending &&
        review.mutate(
          { id: pending.id, approve: action === 'approve', note: note.trim() || null },
          {
            onSuccess: onClose,
            onError: (err) =>
              setError(
                err instanceof ApiError && err.status === 409
                  ? t('agents.owner.alreadyReviewed')
                  : err instanceof ApiError && err.status === 400
                    ? t('agents.owner.stale')
                    : t('common.saveError'),
              ),
          },
        )
      }
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('agents.owner.note')}</span>
        <textarea rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
