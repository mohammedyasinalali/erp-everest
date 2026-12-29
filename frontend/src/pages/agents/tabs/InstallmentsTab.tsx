import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl, useAgentInstallments, useReviewReceipt } from '../../../agents/api'
import type { InstallmentRow } from '../../../agents/types'
import Dialog from '../../../components/Dialog'
import QueryState from '../../../components/QueryState'
import { ApiError } from '../../../lib/api'
import { formatDate, formatMoney } from '../../../lib/format'
import ReceiptStatusPill from '../../../agents/ReceiptStatusPill'

/** An agent's installments and receipts. <mayReview>: the viewer confirms or rejects a receipt, as they record payments. */
export default function InstallmentsTab({ agentId, mayReview }: { agentId: string; mayReview: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const installments = useAgentInstallments(agentId)
  const review = useReviewReceipt()
  const [rejecting, setRejecting] = useState<InstallmentRow | null>(null)
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)

  function onReviewError(err: unknown) {
    setError(
      err instanceof ApiError && err.code === 'already_reviewed' ? t('receipts.alreadyReviewed') : t('common.saveError'),
    )
  }

  return (
    <>
      <div className="pane-head">
        <p>{t('receipts.explainer')}</p>
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <QueryState query={installments}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="empty">{t('receipts.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="data">
                <thead>
                  <tr>
                    <th>{t('receipts.cols.student')}</th>
                    <th>{t('receipts.cols.university')}</th>
                    <th>{t('receipts.cols.amount')}</th>
                    <th>{t('receipts.cols.dueOn')}</th>
                    <th>{t('receipts.cols.receipt')}</th>
                    <th>
                      <span className="sr-only">{t('common.actions')}</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((row) => (
                    <tr key={row.id}>
                      <td>{row.studentName}</td>
                      <td>{row.universityName}</td>
                      <td>{formatMoney(row.amount, lang)}</td>
                      <td>{formatDate(row.dueOn, lang)}</td>
                      <td>
                        <ReceiptStatusPill row={row} />
                      </td>
                      <td className="act">
                        {row.latestReceipt?.file && row.status !== 'Rejected' && (
                          <a className="btn sm" href={fileUrl(row.latestReceipt.file.id)} target="_blank" rel="noreferrer">
                            {t('receipts.view')}
                          </a>
                        )}
                        {mayReview && row.status === 'PendingReview' && row.latestReceipt && (
                          <>
                            <button
                              type="button"
                              className="btn sm"
                              onClick={() => {
                                setError(null)
                                setReason('')
                                setRejecting(row)
                              }}
                            >
                              {t('receipts.reject')}
                            </button>
                            <button
                              type="button"
                              className="btn sm primary"
                              disabled={review.isPending}
                              onClick={() => {
                                setError(null)
                                review.mutate(
                                  { receiptId: row.latestReceipt!.id, action: 'confirm' },
                                  { onError: onReviewError },
                                )
                              }}
                            >
                              {t('receipts.confirm')}
                            </button>
                          </>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )
        }
      </QueryState>

      <Dialog
        open={rejecting !== null}
        title={t('receipts.rejectTitle')}
        subtitle={
          rejecting
            ? t('receipts.rejectSubtitle', {
                student: rejecting.studentName,
                amount: formatMoney(rejecting.amount, lang),
              })
            : undefined
        }
        submitLabel={t('receipts.reject')}
        submitting={review.isPending}
        danger
        onClose={() => setRejecting(null)}
        onSubmit={() => {
          if (!rejecting?.latestReceipt) return
          review.mutate(
            { receiptId: rejecting.latestReceipt.id, action: 'reject', reason: reason.trim() },
            {
              onSuccess: () => setRejecting(null),
              onError: (err) => {
                setRejecting(null)
                onReviewError(err)
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('receipts.reason')}</span>
          <textarea
            name="reason"
            required
            maxLength={500}
            placeholder={t('receipts.reasonPlaceholder')}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
        </label>
      </Dialog>
    </>
  )
}
