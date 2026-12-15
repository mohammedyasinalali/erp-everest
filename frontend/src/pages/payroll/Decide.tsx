import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { useDecide } from '../../payroll/api'

/** Approve, or refuse with a reason: only the CEO decides what has a financial effect on pay (R09-01, R09-03). */
export default function Decide({ what, id, label }: { what: 'contracts' | 'items' | 'adjustments'; id: string; label: string }) {
  const { t } = useTranslation()
  const decide = useDecide()
  const [refusing, setRefusing] = useState(false)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const fail = (e: Error) => setError(e instanceof ApiError && e.code === 'month_closed' ? t('payroll.errors.month_closed') : e instanceof ApiError && e.code === 'duplicate' ? t('payroll.errors.duplicate') : t('common.saveError'))

  return (
    <span className="toolbar">
      <button
        type="button"
        className="btn small primary"
        aria-label={`${t('payroll.approve')} · ${label}`}
        disabled={decide.isPending}
        onClick={() => { setError(null); decide.mutate({ what, id, decision: { approve: true } }, { onError: fail }) }}
      >
        {t('payroll.approve')}
      </button>
      <button type="button" className="btn small" aria-label={`${t('payroll.refuse')} · ${label}`} onClick={() => { setNote(''); setError(null); setRefusing(true) }}>
        {t('payroll.refuse')}
      </button>
      {error && !refusing && (
        <small className="notice" role="alert">
          {error}
        </small>
      )}
      <Dialog
        open={refusing}
        title={t('payroll.refuseTitle')}
        subtitle={label}
        submitLabel={t('payroll.refuse')}
        danger
        submitting={decide.isPending}
        onClose={() => setRefusing(false)}
        onSubmit={() => {
          if (!note.trim()) return setError(t('payroll.reasonNeeded'))
          decide.mutate({ what, id, decision: { approve: false, note: note.trim() } }, { onSuccess: () => setRefusing(false), onError: fail })
        }}
      >
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <label className="field">
          <span>{t('payroll.reason')}</span>
          <input value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
        </label>
      </Dialog>
    </span>
  )
}

/** The pill for where an item stands. */
export function ApprovalPill({ approval, disputed }: { approval: 'Pending' | 'Approved' | 'Rejected'; disputed?: boolean }) {
  const { t } = useTranslation()
  if (disputed) return <span className="pill warn">{t('payroll.disputed')}</span>
  return <span className={`pill${approval === 'Approved' ? ' ok' : approval === 'Rejected' ? ' rejected' : ' warn'}`}>{t(`payroll.approvals.${approval}`)}</span>
}
