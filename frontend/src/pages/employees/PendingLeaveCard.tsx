import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { useReviewLeave } from '../../employees/api'
import { LeaveDates, LeaveStatusPill, LeaveTrail } from '../../employees/LeaveBits'
import type { PendingLeave } from '../../employees/types'
import { ApiError } from '../../lib/api'
import { refused } from '../../lib/refusal'

/**
 * Leave requests going up the chain (R09-01), with approve / reject on the ones waiting for the signed-in
 * user. Management sees every request and whose step it's at; a manager only their team's.
 */
export default function PendingLeaveCard({
  requests,
  title,
  linkEmployees = true,
}: {
  requests: PendingLeave[]
  title?: string
  /** Employee pages are management's; a manager sees names without links. */
  linkEmployees?: boolean
}) {
  const { t } = useTranslation()
  const review = useReviewLeave()
  const [rejecting, setRejecting] = useState<PendingLeave | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function onError(err: unknown) {
    setError(
      err instanceof ApiError && err.status === 409
        ? t('leave.errors.alreadyReviewed')
        : err instanceof ApiError && err.status === 403
          ? t('leave.errors.notYourStep')
          : t('common.saveError'),
    )
  }

  if (requests.length === 0) return null

  return (
    <section className="card">
      <div className="pane-head">
        <div>
          <h2 style={{ margin: 0 }}>{title ?? t('employees.pending.title')}</h2>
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
              <th>{t('leave.cols.status')}</th>
              <th>
                <span className="sr-only">{t('common.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {requests.map((r) => (
              <tr key={r.id}>
                <td>
                  {linkEmployees ? (
                    <Link to={`/employees/${r.employeeId}`}>
                      <b>{r.employeeName}</b>
                    </Link>
                  ) : (
                    <b>{r.employeeName}</b>
                  )}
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
                <td>
                  <LeaveStatusPill status="Pending" step={r.step} />
                  <LeaveTrail manager={r.managerApprovedBy} deputy={r.deputyApprovedBy} />
                </td>
                <td className="act">
                  {r.canReview && (
                    <>
                  <button
                    type="button"
                    className="btn sm"
                    onClick={() => {
                      setError(null)
                      setNote('')
                      setProblem(null)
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
                    </>
                  )}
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
        problem={problem}
        onClose={() => setRejecting(null)}
        onSubmit={() => {
          if (!rejecting) return
          setProblem(null)
          review.mutate(
            { id: rejecting.id, action: 'reject', note: note.trim() },
            {
              onSuccess: () => setRejecting(null),
              onError: (err) => {
                // Not theirs to decide any more: the page says why.
                if (err instanceof ApiError && (err.status === 409 || err.status === 403)) {
                  setRejecting(null)
                  onError(err)
                } else setProblem(refused(err, t))
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('leave.rejectReason')}</span>
          <textarea name="note" required maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </Dialog>
    </section>
  )
}
