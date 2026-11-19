import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { useReviewLeave } from '../../employees/api'
import { LeaveDates } from '../../employees/LeaveBits'
import type { PendingLeave } from '../../employees/types'
import { ApiError } from '../../lib/api'

/** Leave requests waiting for the admin, with approve / reject right there. */
export default function PendingLeaveCard({ requests }: { requests: PendingLeave[] }) {
  const { t } = useTranslation()
  const review = useReviewLeave()
  const [rejecting, setRejecting] = useState<PendingLeave | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)

  function onError(err: unknown) {
    setError(err instanceof ApiError && err.status === 409 ? t('leave.errors.alreadyReviewed') : t('common.saveError'))
  }

  if (requests.length === 0) return null

  return (
    <section className="card">
      <div className="pane-head">
        <div>
          <h2 style={{ margin: 0 }}>{t('employees.pending.title')}</h2>
          <p>{t('employees.pending.subtitle', { count: requests.length })}</p>
        </div>
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="table-wrap">
        <table className="data">
          <thead>
            <tr>
              <th>{t('employees.cols.employee')}</th>
              <th>{t('leave.cols.type')}</th>
              <th>{t('leave.cols.dates')}</th>
              <th>{t('leave.cols.days')}</th>
              <th className="hide-sm">{t('employees.pending.balance')}</th>
              <th>
                <span className="sr-only">{t('common.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {requests.map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/employees/${r.employeeId}`}>
                    <b>{r.employeeName}</b>
                  </Link>
                  <small className="muted" style={{ display: 'block' }}>
                    {r.reason ?? t(`departments.${r.department}`)}
                  </small>
                </td>
                <td>{t(`leave.types.${r.type}`)}</td>
                <td>
                  <LeaveDates from={r.startsOn} to={r.endsOn} />
                </td>
                <td>{t('leave.days', { count: r.workingDays })}</td>
                <td className="hide-sm">
                  {r.type === 'Annual' ? (
                    <span className={r.annualLeaveRemaining < r.workingDays ? 'pill warn' : 'pill muted'}>
                      {t('employees.pending.remaining', { count: r.annualLeaveRemaining })}
                    </span>
                  ) : (
                    '—'
                  )}
                </td>
                <td className="act">
                  <button
                    type="button"
                    className="btn sm"
                    onClick={() => {
                      setError(null)
                      setNote('')
                      setRejecting(r)
                    }}
                  >
                    {t('leave.reject')}
                  </button>
                  <button
                    type="button"
                    className="btn sm primary"
                    disabled={review.isPending}
                    onClick={() => {
                      setError(null)
                      review.mutate({ id: r.id, action: 'approve' }, { onError })
                    }}
                  >
                    {t('leave.approve')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <Dialog
        open={rejecting !== null}
        title={t('leave.rejectTitle', { name: rejecting?.employeeName ?? '' })}
        submitLabel={t('leave.reject')}
        submitting={review.isPending}
        danger
        onClose={() => setRejecting(null)}
        onSubmit={() => {
          if (!rejecting || !note.trim()) return
          review.mutate(
            { id: rejecting.id, action: 'reject', note: note.trim() },
            {
              onSuccess: () => setRejecting(null),
              onError: (err) => {
                setRejecting(null)
                onError(err)
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('leave.rejectReason')}</span>
          <textarea required maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </Dialog>
    </section>
  )
}
