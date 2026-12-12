import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../../agents/api'
import ReceiptStatusPill from '../../agents/ReceiptStatusPill'
import type { InstallmentRow } from '../../agents/types'
import QueryState from '../../components/QueryState'
import { formatDate, formatMoney } from '../../lib/format'
import { usePortalInstallments } from '../../portal/api'
import PortalPageHead from './PortalPageHead'
import UploadReceiptDialog from './UploadReceiptDialog'

const needsReceipt = (row: InstallmentRow) => row.status === 'AwaitingReceipt' || row.status === 'Rejected'

export default function PortalInstallmentsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const installments = usePortalInstallments()
  const [dialog, setDialog] = useState<{ row: InstallmentRow | null } | null>(null)

  const rows = installments.data ?? []
  const missing = rows.filter(needsReceipt)
  // Agents may also pay early, so upcoming installments can take a receipt too.
  const uploadable = rows.filter((r) => needsReceipt(r) || r.status === 'Upcoming')

  return (
    <>
      <PortalPageHead title={t('portal.nav.installments')} subtitle={t('portal.installments.subtitle')} />

      {missing.length > 0 && (
        <div className="banner" role="status">
          <span>{t('portal.installments.banner', { count: missing.length })}</span>
          <button type="button" className="btn sm primary" onClick={() => setDialog({ row: null })}>
            {t('portal.installments.upload')}
          </button>
        </div>
      )}

      <section className="card">
        <QueryState query={installments}>
          {(list) =>
            list.length === 0 ? (
              <p className="empty">{t('portal.installments.none')}</p>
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
                    {list.map((row) => (
                      <tr key={row.id}>
                        <td>{row.studentName}</td>
                        <td>{row.universityName}</td>
                        <td>{formatMoney(row.amount, lang)}</td>
                        <td>{formatDate(row.dueOn, lang)}</td>
                        <td>
                          <ReceiptStatusPill row={row} />
                        </td>
                        <td className="act">
                          {row.status === 'AwaitingReceipt' && (
                            <button type="button" className="btn sm primary" onClick={() => setDialog({ row })}>
                              {t('portal.installments.upload')}
                            </button>
                          )}
                          {row.status === 'Rejected' && (
                            <button type="button" className="btn sm" onClick={() => setDialog({ row })}>
                              {t('portal.installments.reupload')}
                            </button>
                          )}
                          {row.status === 'Upcoming' && (
                            // Not due yet, but the agent may already have paid: the API takes it.
                            <button type="button" className="btn sm" onClick={() => setDialog({ row })}>
                              {t('portal.installments.uploadEarly')}
                            </button>
                          )}
                          {(row.status === 'PendingReview' || row.status === 'Confirmed') &&
                            row.latestReceipt &&
                            (row.latestReceipt.file ? (
                              <a className="btn sm" href={fileUrl(row.latestReceipt.file.id)} target="_blank" rel="noreferrer">
                                {t('receipts.view')}
                              </a>
                            ) : (
                              <span className="muted">{t('portal.installments.previousAgent')}</span>
                            ))}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>

      <UploadReceiptDialog
        open={dialog !== null}
        installment={dialog?.row ?? null}
        choices={missing.length > 0 ? missing : uploadable}
        onClose={() => setDialog(null)}
      />
    </>
  )
}
