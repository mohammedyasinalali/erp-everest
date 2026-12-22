import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import ContactButtons from '../../components/ContactButtons'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { useEmployee, useEmployeeStatus, useRecordLeave, useReviewLeave } from '../../employees/api'
import { LeaveTable } from '../../employees/LeaveBits'
import LeaveFormDialog from '../../employees/LeaveFormDialog'
import type { EmployeeProfile } from '../../employees/types'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, todayIso } from '../../lib/format'
import { refused } from '../../lib/refusal'
import NotFoundPage from '../NotFoundPage'
import DepartureCard from './DepartureCard'
import EmployeeFormDialog from './EmployeeFormDialog'

export default function EmployeeProfilePage() {
  const { id = '' } = useParams()
  const employee = useEmployee(id)
  if (employee.error instanceof ApiError && employee.error.status === 404) return <NotFoundPage />
  return <QueryState query={employee}>{(data) => <Profile employee={data} />}</QueryState>
}

function Profile({ employee: e }: { employee: EmployeeProfile }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const lang = i18n.language
  const [editing, setEditing] = useState(false)
  const [recording, setRecording] = useState(false)
  const [leaving, setLeaving] = useState(false)
  const [leftOn, setLeftOn] = useState(todayIso())
  const [rejecting, setRejecting] = useState<string | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  // Of whichever dialog is open.
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const record = useRecordLeave(e.id)
  const status = useEmployeeStatus(e.id)
  const review = useReviewLeave()
  const left = e.status === 'Left'
  const today = todayIso()

  function onReviewError(err: unknown) {
    setError(err instanceof ApiError && err.status === 409 ? t('leave.errors.alreadyReviewed') : t('common.saveError'))
  }

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/employees">{t('employees.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{e.fullName}</span>
      </nav>

      <div className="page-head">
        <div className="who">
          <span className="avatar lg" aria-hidden="true">
            {e.fullName.trim().charAt(0)}
          </span>
          <div>
            <h1 style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
              {e.fullName}
              {left ? (
                <span className="pill muted" style={{ fontSize: 13 }}>
                  {t('employees.status.Left')}
                </span>
              ) : e.awayToday ? (
                <span className="pill warn" style={{ fontSize: 13 }}>
                  {t('employees.awayUntil', {
                    type: t(`leave.types.${e.awayToday.type}`),
                    date: formatDate(e.awayToday.until, lang),
                  })}
                </span>
              ) : (
                <span className="pill info" style={{ fontSize: 13 }}>
                  {t('employees.atWork')}
                </span>
              )}
            </h1>
            <p style={{ display: 'flex', gap: 18, flexWrap: 'wrap', fontSize: 14 }}>
              <span>
                {e.jobTitle} · {t(`departments.${e.department}`)}
              </span>
              <span className="phone-line">
                <span dir="ltr">{e.phone}</span>
                <ContactButtons phone={e.phone} name={e.fullName} />
              </span>
              <span>{t('employees.hiredOn', { date: formatDate(e.hiredOn, lang, { withYear: true }) })}</span>
              {e.monthlySalary && <span>{t('employees.salaryLine', { amount: formatMoney(e.monthlySalary, lang) })}</span>}
              {left && e.leftOn && <span>{t('employees.leftOn', { date: formatDate(e.leftOn, lang, { withYear: true }) })}</span>}
              {e.manager && <span>{t('employees.managerIs', { name: e.manager.name })}</span>}
              <span>
                {e.loginEmail ? (
                  <>
                    {t('agents.login')}: <span dir="ltr">{e.loginEmail}</span>
                  </>
                ) : (
                  t('agents.noLogin')
                )}
              </span>
            </p>
          </div>
        </div>
        <div className="actions">
          {can(state.user, 'payroll.manage') && (
            <Link className="btn" to={`/payroll/employees/${e.id}`}>
              {t('payroll.contracts.versions')}
            </Link>
          )}
          <button type="button" className="btn" onClick={() => setEditing(true)}>
            {t('common.edit')}
          </button>
          {left ? (
            <button type="button" className="btn" disabled={status.isPending} onClick={() => status.mutate({ action: 'reinstate' })}>
              {t('employees.reinstate')}
            </button>
          ) : (
            <>
              <button type="button" className="btn danger" onClick={() => { setProblem(null); setLeaving(true) }}>
                {t('employees.markLeft')}
              </button>
              <button type="button" className="btn primary" onClick={() => setRecording(true)}>
                {t('employees.recordLeave')}
              </button>
            </>
          )}
        </div>
      </div>

      <div className="boxes three">
        <StatBox
          label={t('employees.balance.remaining', { year: e.balance.year })}
          value={t('leave.days', { count: e.balance.remaining })}
          alert={e.balance.remaining < 0}
          note={<span className="pill muted">{t('employees.balance.of', { count: e.balance.allowance })}</span>}
        />
        <StatBox label={t('employees.balance.taken')} value={t('leave.days', { count: e.balance.taken })} />
        <StatBox
          label={t('employees.balance.pending')}
          value={t('leave.days', { count: e.balance.pending })}
          note={e.balance.pending > 0 && <span className="pill warn">{t('employees.stats.pendingNote')}</span>}
        />
      </div>

      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <section className="card">
        <div className="pane-head">
          <h2 style={{ margin: 0 }}>{t('employees.history')}</h2>
        </div>
        <LeaveTable
          rows={e.leave}
          actions={(r) => (
            <>
              {r.status === 'Pending' && (
                <>
                  <button
                    type="button"
                    className="btn sm"
                    onClick={() => {
                      setNote('')
                      setProblem(null)
                      setRejecting(r.id)
                    }}
                  >
                    {t('leave.reject')}
                  </button>
                  <button
                    type="button"
                    className="btn sm primary"
                    disabled={review.isPending}
                    onClick={() => review.mutate({ id: r.id, action: 'approve' }, { onError: onReviewError })}
                  >
                    {t('leave.approve')}
                  </button>
                </>
              )}
              {r.status === 'Approved' && r.startsOn > today && (
                <button
                  type="button"
                  className="btn sm"
                  disabled={review.isPending}
                  onClick={() => review.mutate({ id: r.id, action: 'cancel' }, { onError: onReviewError })}
                >
                  {t('leave.cancel')}
                </button>
              )}
            </>
          )}
        />
      </section>

      {e.notes && (
        <section className="card">
          <h2>{t('agents.form.notes')}</h2>
          <p style={{ margin: 0, whiteSpace: 'pre-wrap' }}>{e.notes}</p>
        </section>
      )}

      <DepartureCard employee={e} />

      <EmployeeFormDialog open={editing} employee={e} onClose={() => setEditing(false)} onSaved={() => setEditing(false)} />

      <LeaveFormDialog
        open={recording}
        title={t('employees.recordLeave')}
        subtitle={t('employees.recordLeaveHint', { name: e.fullName })}
        submitLabel={t('common.save')}
        allowPast
        submitting={record.isPending}
        onClose={() => setRecording(false)}
        onSubmit={(input, fail) => record.mutate(input, { onSuccess: () => setRecording(false), onError: fail })}
      />

      <Dialog
        open={leaving}
        title={t('employees.markLeftTitle', { name: e.fullName })}
        subtitle={t('employees.markLeftBody')}
        submitLabel={t('employees.markLeft')}
        submitting={status.isPending}
        danger
        problem={problem}
        onClose={() => setLeaving(false)}
        onSubmit={() =>
          status.mutate(
            { action: 'left', leftOn },
            {
              onSuccess: () => setLeaving(false),
              onError: (err) => setProblem(refused(err, t, { leftOn: t('employees.errors.leftOn') })),
            },
          )
        }
      >
        <label className="field">
          <span>{t('employees.leftOnLabel')}</span>
          <input name="leftOn" type="date" required min={e.hiredOn} value={leftOn} onChange={(ev) => setLeftOn(ev.target.value)} />
        </label>
      </Dialog>

      <Dialog
        open={rejecting !== null}
        title={t('leave.rejectTitle', { name: e.fullName })}
        submitLabel={t('leave.reject')}
        submitting={review.isPending}
        danger
        problem={problem}
        onClose={() => setRejecting(null)}
        onSubmit={() => {
          if (!rejecting) return
          setProblem(null)
          review.mutate(
            { id: rejecting, action: 'reject', note: note.trim() },
            {
              onSuccess: () => setRejecting(null),
              onError: (err) => {
                // Not theirs to decide any more: the page says why.
                if (err instanceof ApiError && (err.status === 409 || err.status === 403)) {
                  setRejecting(null)
                  onReviewError(err)
                } else setProblem(refused(err, t))
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('leave.rejectReason')}</span>
          <textarea name="note" required maxLength={500} value={note} onChange={(ev) => setNote(ev.target.value)} />
        </label>
      </Dialog>
    </>
  )
}
