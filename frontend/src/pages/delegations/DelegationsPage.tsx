import { useState } from 'react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { useDelegationAction, useDelegationOptions, useDelegations, useRequestDelegation } from '../../delegations/api'
import type { DelegationOptions, DelegationRow } from '../../delegations/types'
import { ApiError } from '../../lib/api'
import { companyDay, endOfCompanyDay, formatDate, todayIso } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useAssignees } from '../../tasks/api'

function errorText(err: unknown, t: TFunction): string {
  if (err instanceof ApiError) {
    if (err.code && ['managers_only', 'own_delegation', 'already_decided', 'already_closed', 'not_yours'].includes(err.code))
      return t(`delegations.errors.${err.code}`)
    if (err.status === 403) return t('delegations.errors.forbidden')
  }
  return t('common.saveError')
}

/** Why a form was refused, by field. */
function delegationProblem(err: unknown, t: TFunction): FormProblem {
  if (!(err instanceof ApiError) || err.status !== 400) return { text: errorText(err, t) }
  return refused(err, t, {
    delegation: t('delegations.errors.over'),
    delegateId: t('delegations.errors.delegateId'),
    permissions: t('delegations.errors.permissions'),
    endsAt: t('delegations.errors.endsAt'),
  })
}

function pill(d: DelegationRow): string {
  if (d.inForce) return 'ok'
  if (d.status === 'Pending') return 'warn'
  if (d.status === 'Rejected') return 'rejected'
  return 'muted'
}

/** The state a person reads: an approved one is in force, not started yet, or over. */
function stateKey(d: DelegationRow): string {
  if (d.status !== 'Approved') return d.status
  return d.inForce ? 'InForce' : d.expired ? 'Expired' : 'NotStarted'
}

/**
 * Delegations (R11-03): a manager lends part of their permissions to an employee until a set day, once the deputy or
 * the CEO approves. Approving what's paid out is never lent.
 */
export default function DelegationsPage() {
  const { t, i18n } = useTranslation()
  const list = useDelegations()
  const options = useDelegationOptions()
  const act = useDelegationAction()
  const [asking, setAsking] = useState(false)
  const [deciding, setDeciding] = useState<{ row: DelegationRow; action: 'approve' | 'reject' } | null>(null)
  const [revoking, setRevoking] = useState<DelegationRow | null>(null)
  const [error, setError] = useState<string | null>(null)
  const when = (iso: string) => formatDate(companyDay(iso), i18n.language, { withYear: true })

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('delegations.title')}</h1>
          <p>{t('delegations.subtitle')}</p>
        </div>
        {options.data?.canRequest && (
          <button type="button" className="btn primary" onClick={() => setAsking(true)}>
            + {t('delegations.request')}
          </button>
        )}
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <QueryState query={list}>
        {(rows) =>
          rows.length === 0 ? (
            <section className="card">
              <p className="empty">{t('delegations.none')}</p>
            </section>
          ) : (
            <section className="card">
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('delegations.code')}</th>
                      <th>{t('delegations.manager')}</th>
                      <th>{t('delegations.employee')}</th>
                      <th>{t('delegations.scope')}</th>
                      <th>{t('delegations.until')}</th>
                      <th>{t('delegations.state')}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((d) => (
                      <tr key={d.id}>
                        <td>
                          <bdi>{d.code}</bdi>
                        </td>
                        <td>
                          <bdi>{d.delegator.name}</bdi>
                        </td>
                        <td>
                          <bdi>{d.delegate.name}</bdi>
                        </td>
                        <td>
                          <ul style={{ margin: 0, paddingInlineStart: '1.1rem' }}>
                            {d.permissions.map((p) => (
                              <li key={p}>{t(`permissions.${p}`, { defaultValue: p })}</li>
                            ))}
                          </ul>
                          <span className="muted" dir="auto">
                            {d.reason}
                          </span>
                        </td>
                        <td>{when(d.endsAt)}</td>
                        <td>
                          <span className={`pill ${pill(d)}`}>{t(`delegations.states.${stateKey(d)}`)}</span>
                          {d.decisionNote && (
                            <div className="muted" dir="auto">
                              {d.decidedBy?.name}: {d.decisionNote}
                            </div>
                          )}
                        </td>
                        <td>
                          <div className="actions">
                            {d.canDecide && (
                              <>
                                <button type="button" className="btn primary" onClick={() => setDeciding({ row: d, action: 'approve' })}>
                                  {t('delegations.approve')}
                                </button>
                                <button type="button" className="btn danger" onClick={() => setDeciding({ row: d, action: 'reject' })}>
                                  {t('delegations.reject')}
                                </button>
                              </>
                            )}
                            {d.canRevoke && (
                              <button
                                type="button"
                                className="btn"
                                aria-label={t('delegations.revokeNamed', { code: d.code })}
                                onClick={() => setRevoking(d)}
                              >
                                {t(d.status === 'Pending' ? 'delegations.withdraw' : 'delegations.revoke')}
                              </button>
                            )}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>
          )
        }
      </QueryState>

      {options.data?.canRequest && <RequestDialog options={options.data} open={asking} onClose={() => setAsking(false)} />}
      <DecideDialog target={deciding} onClose={() => setDeciding(null)} />
      <Dialog
        open={revoking !== null}
        title={t('delegations.revokeTitle', { code: revoking?.code ?? '' })}
        subtitle={t('delegations.revokeHint')}
        submitLabel={t('delegations.revoke')}
        submitting={act.isPending}
        danger
        onSubmit={() => {
          if (!revoking) return
          act.mutate(
            { id: revoking.id, action: 'revoke' },
            {
              onSuccess: () => {
                setError(null)
                setRevoking(null)
              },
              onError: (err) => {
                setError(errorText(err, t))
                setRevoking(null)
              },
            },
          )
        }}
        onClose={() => setRevoking(null)}
      />
    </>
  )
}

/** The last whole day within the longest a delegation runs, counted from now. */
const lastDay = (maxDays: number) => companyDay(new Date(Date.now() + (maxDays - 1) * 24 * 60 * 60 * 1000).toISOString())

function RequestDialog({ options, open, onClose }: { options: DelegationOptions; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const people = useAssignees({ enabled: open })
  const save = useRequestDelegation()
  const [delegateId, setDelegateId] = useState('')
  const [chosen, setChosen] = useState<string[]>([])
  const [until, setUntil] = useState('')
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setDelegateId('')
      setChosen([])
      setUntil('')
      setReason('')
      setProblem(null)
    }
  }

  function submit() {
    save.mutate(
      // Until the end of the chosen day.
      { delegateId, permissions: chosen, reason: reason.trim(), endsAt: endOfCompanyDay(until) },
      { onSuccess: onClose, onError: (err) => setProblem(delegationProblem(err, t)) },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('delegations.requestTitle')}
      subtitle={t('delegations.requestHint', { count: options.maxDays })}
      submitLabel={t('delegations.send')}
      submitting={save.isPending}
      check={() => ({ permissions: chosen.length === 0 && t('delegations.errors.permissions') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('delegations.employee')}</span>
        <select name="delegateId" required value={delegateId} onChange={(e) => setDelegateId(e.target.value)}>
          <option value="">{t('delegations.choose')}</option>
          {(people.data ?? []).map((p) => (
            <option key={p.id} value={p.id}>
              {p.name}
            </option>
          ))}
        </select>
      </label>
      <fieldset className="field">
        <legend>{t('delegations.scope')}</legend>
        <div className="checks stack">
          {options.delegable.map((p) => (
            <label key={p}>
              <input
                type="checkbox"
                name="permissions"
                checked={chosen.includes(p)}
                onChange={(e) => setChosen(e.target.checked ? [...chosen, p] : chosen.filter((c) => c !== p))}
              />
              {t(`permissions.${p}`, { defaultValue: p })}
            </label>
          ))}
        </div>
      </fieldset>
      <label className="field">
        <span>{t('delegations.untilDay')}</span>
        <input
          name="endsAt"
          required
          type="date"
          min={todayIso()}
          max={lastDay(options.maxDays)}
          value={until}
          onChange={(e) => setUntil(e.target.value)}
        />
      </label>
      <label className="field">
        <span>{t('delegations.reason')}</span>
        <textarea name="reason" required dir="auto" maxLength={1000} rows={2} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}

function DecideDialog({ target, onClose }: { target: { row: DelegationRow; action: 'approve' | 'reject' } | null; onClose: () => void }) {
  const { t } = useTranslation()
  const act = useDelegationAction()
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState(target)

  if (target !== shown) {
    setShown(target)
    if (target) {
      setNote('')
      setProblem(null)
    }
  }

  const rejecting = target?.action === 'reject'

  function submit() {
    if (!target) return
    act.mutate(
      { id: target.row.id, action: target.action, note: note.trim() || null },
      { onSuccess: onClose, onError: (err) => setProblem(delegationProblem(err, t)) },
    )
  }

  return (
    <Dialog
      open={target !== null}
      title={t(rejecting ? 'delegations.rejectTitle' : 'delegations.approveTitle', { code: target?.row.code ?? '' })}
      subtitle={target ? t('delegations.decideHint', { manager: target.row.delegator.name, employee: target.row.delegate.name }) : undefined}
      submitLabel={t(rejecting ? 'delegations.reject' : 'delegations.approve')}
      submitting={act.isPending}
      danger={rejecting}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t(rejecting ? 'delegations.rejectReason' : 'delegations.note')}</span>
        <textarea name="note" required={rejecting} dir="auto" maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
