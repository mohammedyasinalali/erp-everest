import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { refused } from '../../lib/refusal'
import { useDecide } from '../../payroll/api'

/**
 * Approve, or refuse with a reason: only the CEO decides what has a financial effect on pay (R09-01, R09-03). With
 * `only="refuse"` it ends a dispute against an item that was already approved.
 */
export default function Decide({
  what,
  id,
  label,
  only,
}: {
  what: 'contracts' | 'items' | 'adjustments'
  id: string
  label: string
  only?: 'refuse'
}) {
  const { t } = useTranslation()
  const decide = useDecide()
  const [refusing, setRefusing] = useState(false)
  const [note, setNote] = useState('')
  /** Why approving failed; refusing says it in its dialog. */
  const [error, setError] = useState<string | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const byCode = (e: Error) => (e instanceof ApiError && (e.code === 'month_closed' || e.code === 'duplicate') ? t(`payroll.errors.${e.code}`) : null)

  return (
    <span className="toolbar">
      {!only && (
        <button
          type="button"
          className="btn small primary"
          aria-label={`${t('payroll.approve')} · ${label}`}
          disabled={decide.isPending}
          onClick={() => { setError(null); decide.mutate({ what, id, decision: { approve: true } }, { onError: (e) => setError(byCode(e) ?? t('common.saveError')) }) }}
        >
          {t('payroll.approve')}
        </button>
      )}
      <button type="button" className="btn small" aria-label={`${t('payroll.refuse')} · ${label}`} onClick={() => { setNote(''); setError(null); setProblem(null); setRefusing(true) }}>
        {t('payroll.refuse')}
      </button>
      {error && (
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
        problem={problem}
        onClose={() => setRefusing(false)}
        onSubmit={() => {
          setProblem(null)
          decide.mutate(
            { what, id, decision: { approve: false, note: note.trim() } },
            {
              onSuccess: () => setRefusing(false),
              onError: (e) => {
                const text = byCode(e)
                const changed = t('payroll.errors.changed')
                setProblem(text ? { text } : refused(e, t, { item: changed, decision: changed }))
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('payroll.reason')}</span>
          <input name="note" required value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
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
