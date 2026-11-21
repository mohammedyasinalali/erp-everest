import { useTranslation } from 'react-i18next'
import { isToday } from '../lib/format'
import type { InstallmentRow } from './types'

/** The receipt state of an installment, worded like the mockups. Used by staff screens and the portal. */
export default function ReceiptStatusPill({ row }: { row: Pick<InstallmentRow, 'status' | 'daysOverdue' | 'latestReceipt'> }) {
  const { t } = useTranslation()
  switch (row.status) {
    case 'PendingReview':
      return (
        <span className="pill info">
          {row.latestReceipt && isToday(row.latestReceipt.submittedAt)
            ? t('receipts.status.uploadedToday')
            : t('receipts.status.PendingReview')}
        </span>
      )
    case 'AwaitingReceipt':
      return <span className="pill warn">{t('receipts.status.notUploaded', { count: row.daysOverdue })}</span>
    case 'Rejected':
      return (
        <span className="pill rejected" title={row.latestReceipt?.rejectionReason ?? undefined}>
          {t('receipts.status.rejected', { reason: row.latestReceipt?.rejectionReason ?? '' })}
        </span>
      )
    case 'Confirmed':
      return <span className="pill ok">{t('receipts.status.Confirmed')}</span>
    default:
      return <span className="pill muted">{t('receipts.status.Upcoming')}</span>
  }
}
