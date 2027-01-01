import { useState } from 'react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { useAgentCommissions, useApprovePayout, useApproveShare, useRequestPayout, useWithdrawPayout } from '../../../agents/api'
import { commissionStatusPill, type StaffCommissionRow } from '../../../agents/types'
import { useAuth } from '../../../auth/context'
import { can } from '../../../auth/types'
import Dialog from '../../../components/Dialog'
import type { FormProblem } from '../../../components/Form'
import QueryState from '../../../components/QueryState'
import { ApiError } from '../../../lib/api'
import { formatDate, formatMoney, formatMoneyList, sumByCurrency, type Currency } from '../../../lib/format'
import { refused } from '../../../lib/refusal'
import { useTreasury } from '../../../treasury/api'

type Confirming = 'request' | 'withdraw' | 'approve' | null

/** What's still owed on a share, once grants and advances are set against it. */
const left = (c: StaffCommissionRow) => ({ amount: c.remaining, currency: c.amount.currency })

/**
 * The agent's share on each student, and its four hands (R05-01): the account owner enters it, accounting approves
 * it, accounting asks for the payout and the CEO approves it. Until then accounting can take the request back, so a
 * share can be corrected. A share above Everest's own commission shows as a difference to review, paid or not (R05-02).
 */
export default function CommissionsTab({ agentId }: { agentId: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const commissions = useAgentCommissions(agentId)
  const request = useRequestPayout(agentId)
  const withdraw = useWithdrawPayout(agentId)
  const approvePayout = useApprovePayout(agentId)
  const approveShare = useApproveShare()
  const [confirming, setConfirming] = useState<Confirming>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [from, setFrom] = useState<Partial<Record<Currency, { locationId: string; rate: string }>>>({})
  const [note, setNote] = useState('')
  const [takenBy, setTakenBy] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const locations = useTreasury(confirming === 'approve').data?.locations.filter((l) => !l.closedOn) ?? []
  const data = commissions.data
  // A share on a cancelled registration is owed to nobody: there is nothing to ask a payout for.
  const due = data?.rows.filter((c) => c.status === 'Due' && !c.registrationCancelled) ?? []
  const asked = data?.rows.filter((c) => c.status === 'PayoutRequested') ?? []
  const pending = confirming === 'request' ? request : confirming === 'withdraw' ? withdraw : approvePayout
  const chosen = confirming === 'request' ? due : asked
  const totals = sumByCurrency(chosen.map(left))

  function close() {
    request.reset()
    withdraw.reset()
    approvePayout.reset()
    setFrom({})
    setNote('')
    setTakenBy('')
    setProblem(null)
    setConfirming(null)
  }

  function submit() {
    // Keep the dialog open on failure so the error is seen and the step can be retried.
    if (confirming === 'request') {
      request.mutate(undefined, {
        onSuccess: (result) => {
          setNotice(result.held > 0 ? t('commissions.heldNotice', { count: result.count, held: result.held }) : null)
          setConfirming(null)
        },
        onError: (e) => setProblem(payoutProblem(e, t, totals.length)),
      })
    } else if (confirming === 'withdraw') {
      withdraw.mutate(undefined, {
        onSuccess: () => {
          setNotice(null)
          close()
        },
        onError: (e) => setProblem(payoutProblem(e, t, totals.length)),
      })
    } else {
      approvePayout.mutate(
        {
          from: totals.map(({ currency }) => ({
            currency,
            locationId: from[currency]!.locationId,
            usdRate: currency === 'USD' ? null : Number(from[currency]!.rate),
          })),
          note: note.trim() || null,
          actualRecipient: takenBy.trim() || null,
        },
        {
          onSuccess: (result) => {
            setNotice(result.held > 0 ? t('commissions.heldPayout', { count: result.count, held: result.held }) : null)
            close()
          },
          onError: (e) => setProblem(payoutProblem(e, t, totals.length)),
        },
      )
    }
  }

  return (
    <>
      <div className="pane-head">
        <p>{t('commissions.explainer')}</p>
        {data?.canRequestPayout && (
          <button type="button" className="btn sm" disabled={due.length === 0} onClick={() => setConfirming('request')}>
            {t('commissions.requestPayout')}
          </button>
        )}
        {data?.canWithdrawPayout && (
          <button type="button" className="btn sm" onClick={() => setConfirming('withdraw')}>
            {t('commissions.withdrawPayout')}
          </button>
        )}
        {data?.canApprovePayout && (
          <button type="button" className="btn sm primary" disabled={asked.length === 0} onClick={() => setConfirming('approve')}>
            {t('commissions.approvePayout')}
          </button>
        )}
      </div>

      {notice && (
        <p className="notice" role="status">
          {notice}
        </p>
      )}
      {approveShare.isError && (
        <p className="notice" role="alert">
          {approveError(approveShare.error, t)}
        </p>
      )}

      <QueryState query={commissions}>
        {({ rows }) =>
          rows.length === 0 ? (
            <p className="empty">{t('commissions.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="data">
                <thead>
                  <tr>
                    <th>{t('receipts.cols.student')}</th>
                    <th>{t('receipts.cols.university')}</th>
                    <th>{t('commissions.amount')}</th>
                    {rows.some((r) => r.everestCommission) && <th>{t('commissions.everest')}</th>}
                    <th>{t('commissions.status')}</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {rows.map((c) => (
                    <Row
                      key={c.id}
                      row={c}
                      showEverest={rows.some((r) => r.everestCommission)}
                      approving={approveShare.isPending && approveShare.variables === c.enrollmentId}
                      onApprove={() => approveShare.mutate(c.enrollmentId)}
                      lang={lang}
                    />
                  ))}
                </tbody>
              </table>
            </div>
          )
        }
      </QueryState>

      <Dialog
        open={confirming !== null}
        title={t(titles[confirming ?? 'approve'])}
        subtitle={t(bodies[confirming ?? 'approve'], { count: chosen.length, total: formatMoneyList(totals, lang) })}
        submitLabel={t(confirms[confirming ?? 'approve'])}
        submitting={pending.isPending}
        // Only paying has a rate to ask for: asking for a payout and taking it back move no money.
        check={() =>
          confirming !== 'approve'
            ? {}
            : Object.fromEntries(
                totals.map(({ currency }, i) => [
                  `from[${i}].usdRate`,
                  currency !== 'USD' && !(Number(from[currency]?.rate) > 0) && t('treasury.record.rateNeeded', { currency }),
                ]),
              )
        }
        problem={problem}
        onClose={close}
        onSubmit={submit}
      >
        {confirming === 'approve' && (
          <>
            {totals.map(({ amount, currency }, i) => (
              <div className="toolbar" key={currency}>
                <label className="field">
                  <span>{t('commissions.payFrom', { money: formatMoney({ amount, currency }, lang) })}</span>
                  <select
                    name={`from[${i}].locationId`}
                    required
                    value={from[currency]?.locationId ?? ''}
                    onChange={(e) => setFrom({ ...from, [currency]: { rate: from[currency]?.rate ?? '', locationId: e.target.value } })}
                  >
                    <option value="">—</option>
                    {locations
                      .filter((l) => l.currency === currency)
                      .map((l) => (
                        <option key={l.id} value={l.id} disabled={l.balance < amount}>
                          {l.name} · {formatMoney({ amount: l.balance, currency }, lang)}
                        </option>
                      ))}
                  </select>
                </label>
                {currency !== 'USD' && (
                  <label className="field">
                    <span>{t('treasury.record.rate', { currency })}</span>
                    <input
                      name={`from[${i}].usdRate`}
                      required
                      inputMode="decimal"
                      dir="ltr"
                      value={from[currency]?.rate ?? ''}
                      onChange={(e) => setFrom({ ...from, [currency]: { locationId: from[currency]?.locationId ?? '', rate: e.target.value } })}
                    />
                  </label>
                )}
              </div>
            ))}
            <label className="field">
              <span>{t('commissions.takenBy')}</span>
              <input name="actualRecipient" value={takenBy} maxLength={200} onChange={(e) => setTakenBy(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('commissions.payNote')}</span>
              <input name="note" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
            </label>
            <small className="muted">{t('commissions.payProof')}</small>
          </>
        )}
      </Dialog>
    </>
  )
}

const titles = { request: 'commissions.requestTitle', withdraw: 'commissions.withdrawTitle', approve: 'commissions.payTitle' } as const
const bodies = { request: 'commissions.requestBody', withdraw: 'commissions.withdrawBody', approve: 'commissions.payBody' } as const
const confirms = { request: 'commissions.requestConfirm', withdraw: 'commissions.withdrawConfirm', approve: 'commissions.payConfirm' } as const

function approveError(e: unknown, t: TFunction) {
  const code = e instanceof ApiError ? e.code : undefined
  return code === 'everest_commission_missing' || code === 'deputy_only' ? t(`commissions.errors.${code}`) : t('commissions.approveError')
}

function payoutProblem(e: unknown, t: TFunction, sources: number): FormProblem {
  const code = e instanceof ApiError ? e.code : undefined
  if (code === 'commissions_changed') return { text: t('commissions.errors.commissions_changed') }
  if (code && ['insufficient', 'period_closed'].includes(code)) return { text: t(`treasury.errors.${code}`) }
  return refused(e, t, {
    // A payout in another currency was asked for since the page was opened.
    from: t('commissions.errors.commissions_changed'),
    ...Object.fromEntries(Array.from({ length: sources }, (_, i) => [`from[${i}].locationId`, t('treasury.errors.location_closed')])),
  })
}

function Row({
  row: c,
  showEverest,
  approving,
  onApprove,
  lang,
}: {
  row: StaffCommissionRow
  showEverest: boolean
  approving: boolean
  onApprove: () => void
  lang: string
}) {
  const { t } = useTranslation()
  const { state } = useAuth()
  const covered = c.amount.amount - c.remaining
  const who = [
    c.enteredBy && t('commissions.enteredBy', { name: c.enteredBy }),
    c.approvedBy && t('commissions.approvedBy', { name: c.approvedBy }),
  ]
    .filter(Boolean)
    .join(' · ')

  return (
    <tr>
      <td>
        <Link to={`/students/${c.studentId}`}>{c.studentName}</Link>
      </td>
      <td>{c.universityName}</td>
      <td>
        <span dir="ltr">{formatMoney(c.amount, lang)}</span>
        {c.status !== 'Paid' && covered > 0 && (
          <small className="muted" style={{ display: 'block' }}>
            {t('commissions.remaining', { money: formatMoney(left(c), lang) })}
          </small>
        )}
        {c.obligationId && can(state.user, 'treasury.view') && (
          <small style={{ display: 'block' }}>
            <Link to={`/treasury/obligations/${c.obligationId}`}>{t('commissions.inTreasury')}</Link>
          </small>
        )}
        {c.agreed && (c.agreed.amount !== c.amount.amount || c.agreed.currency !== c.amount.currency) && (
          <small className="muted" style={{ display: 'block' }}>
            {t('commissions.agreed', { money: formatMoney(c.agreed, lang) })}
            {c.differenceReason && <span dir="auto"> · {t('commissions.reason', { reason: c.differenceReason })}</span>}
          </small>
        )}
        {c.difference && (
          <small className="danger-text" style={{ display: 'block' }}>
            {t(c.registrationCancelled ? 'commissions.cancelledDifference' : 'commissions.difference', { amount: formatMoney(c.difference, lang) })}
            {c.everestReducedOn && ` · ${t('commissions.reducedOn', { date: formatDate(c.everestReducedOn, lang, { withYear: true }) })}`}
          </small>
        )}
      </td>
      {showEverest && (
        <td>
          {c.everestCommission ? <span dir="ltr">{formatMoney(c.everestCommission, lang)}</span> : '—'}
          {c.everestUnderReview && (
            <small className="muted" style={{ display: 'block' }}>
              {t('commissions.underReview')}
            </small>
          )}
        </td>
      )}
      <td>
        <span
          className={`pill ${commissionStatusPill[c.status]}`}
          title={c.paidOn ? formatDate(c.paidOn, lang, { withYear: true }) : who || undefined}
        >
          {t(`commissions.${c.status}`)}
        </span>
        {c.registrationCancelled && (
          <small className="danger-text" style={{ display: 'block' }}>
            {t('commissions.registrationCancelled')}
          </small>
        )}
        {who && (
          <small className="muted" style={{ display: 'block' }}>
            {who}
          </small>
        )}
      </td>
      <td>
        {c.canApprove && (
          <button type="button" className="btn sm" disabled={approving} onClick={onApprove}>
            {t('commissions.approve')}
          </button>
        )}
      </td>
    </tr>
  )
}
