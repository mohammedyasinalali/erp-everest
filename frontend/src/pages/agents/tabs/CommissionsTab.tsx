import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAgentCommissions, usePayDueCommissions } from '../../../agents/api'
import Dialog from '../../../components/Dialog'
import QueryState from '../../../components/QueryState'
import { formatDate, formatMoney, formatMoneyList, sumByCurrency } from '../../../lib/format'

export default function CommissionsTab({ agentId }: { agentId: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const commissions = useAgentCommissions(agentId)
  const pay = usePayDueCommissions(agentId)
  const [confirming, setConfirming] = useState(false)
  const due = commissions.data?.filter((c) => c.status === 'Due') ?? []

  return (
    <>
      <div className="pane-head">
        <p>{t('commissions.explainer')}</p>
        <button type="button" className="btn sm primary" disabled={due.length === 0} onClick={() => setConfirming(true)}>
          {t('commissions.payDue')}
        </button>
      </div>

      <QueryState query={commissions}>
        {(rows) =>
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
                    <th>{t('commissions.status')}</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((c) => (
                    <tr key={c.id}>
                      <td>{c.studentName}</td>
                      <td>{c.universityName}</td>
                      <td>{formatMoney(c.amount, lang)}</td>
                      <td>
                        {c.status === 'Due' ? (
                          <span className="pill warn">{t('commissions.Due')}</span>
                        ) : c.status === 'AwaitingCertificate' ? (
                          <span className="pill muted">{t('commissions.AwaitingCertificate')}</span>
                        ) : (
                          <span className="pill ok" title={c.paidOn ? formatDate(c.paidOn, lang, { withYear: true }) : undefined}>
                            {t('commissions.Paid')}
                          </span>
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
        open={confirming}
        title={t('commissions.payTitle')}
        subtitle={t('commissions.payBody', {
          count: due.length,
          total: formatMoneyList(sumByCurrency(due.map((c) => c.amount)), lang),
        })}
        submitLabel={t('commissions.payConfirm')}
        submitting={pay.isPending}
        onClose={() => {
          pay.reset()
          setConfirming(false)
        }}
        // Keep the dialog open on failure so the error is seen and the payment can be retried.
        onSubmit={() => pay.mutate(undefined, { onSuccess: () => setConfirming(false) })}
      >
        {pay.isError && (
          <p className="notice" role="alert">
            {t('common.saveError')}
          </p>
        )}
      </Dialog>
    </>
  )
}
