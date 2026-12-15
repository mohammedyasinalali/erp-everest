import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { useAgentCommissions, useApprovePayout, useApproveShare, useRequestPayout } from '../../../agents/api'
import { commissionStatusPill, type StaffCommissionRow } from '../../../agents/types'
import Dialog from '../../../components/Dialog'
import QueryState from '../../../components/QueryState'
import { formatDate, formatMoney, formatMoneyList, sumByCurrency } from '../../../lib/format'

type Confirming = 'request' | 'approve' | null

/**
 * The agent's share on each student, and its four hands (R05-01): the account owner enters it, accounting approves
 * it, accounting asks for the payout and the CEO approves it. A share above Everest's own commission shows as a
 * difference to review (R05-02).
 */
export default function CommissionsTab({ agentId }: { agentId: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const commissions = useAgentCommissions(agentId)
  const request = useRequestPayout(agentId)
  const approvePayout = useApprovePayout(agentId)
  const approveShare = useApproveShare()
  const [confirming, setConfirming] = useState<Confirming>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const data = commissions.data
  const due = data?.rows.filter((c) => c.status === 'Due') ?? []
  const asked = data?.rows.filter((c) => c.status === 'PayoutRequested') ?? []
  const pending = confirming === 'request' ? request : approvePayout
  const chosen = confirming === 'request' ? due : asked

  function close() {
    request.reset()
    approvePayout.reset()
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
      })
    } else {
      approvePayout.mutate(undefined, {
        onSuccess: () => {
          setNotice(null)
          setConfirming(null)
        },
      })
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
          {t('commissions.approveError')}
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
        title={confirming === 'request' ? t('commissions.requestTitle') : t('commissions.payTitle')}
        subtitle={t(confirming === 'request' ? 'commissions.requestBody' : 'commissions.payBody', {
          count: chosen.length,
          total: formatMoneyList(sumByCurrency(chosen.map((c) => c.amount)), lang),
        })}
        submitLabel={confirming === 'request' ? t('commissions.requestConfirm') : t('commissions.payConfirm')}
        submitting={pending.isPending}
        onClose={close}
        onSubmit={submit}
      >
        {pending.isError && (
          <p className="notice" role="alert">
            {t('common.saveError')}
          </p>
        )}
      </Dialog>
    </>
  )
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
        {c.difference && (
          <small className="danger-text" style={{ display: 'block' }}>
            {t('commissions.difference', { amount: formatMoney(c.difference, lang) })}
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
