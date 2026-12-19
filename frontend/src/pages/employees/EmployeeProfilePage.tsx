import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import ContactButtons from '../../components/ContactButtons'
import Dialog from '../../components/Dialog'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import AssetsCard from '../../departures/AssetsCard'
import { useAssets, useOpenDeparture } from '../../departures/api'
import { useEmployee, useEmployeeStatus, useRecordLeave, useReviewLeave } from '../../employees/api'
import { LeaveTable } from '../../employees/LeaveBits'
import LeaveFormDialog from '../../employees/LeaveFormDialog'
import type { EmployeeProfile } from '../../employees/types'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, todayIso } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'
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
  const [leaveReason, setLeaveReason] = useState('')
  const [leaveError, setLeaveError] = useState<string | null>(null)
  const [rejecting, setRejecting] = useState<string | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const record = useRecordLeave(e.id)
  const status = useEmployeeStatus(e.id)
  const review = useReviewLeave()
  const assets = useAssets(e.id)
  const openDeparture = useOpenDeparture(e.id)
  const navigate = useNavigate()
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
              ) : e.openDepartureId ? (
                <span className="pill warn" style={{ fontSize: 13 }}>
                  {t('departures.leaving')}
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
              {e.openDepartureId ? (
                <Link className="btn" to={`/departures/${e.openDepartureId}`}>
                  {t('departures.file')}
                </Link>
              ) : (
                <button
                  type="button"
                  className="btn danger"
                  onClick={() => {
                    setLeaveReason('')
                    setLeaveError(null)
                    setLeaving(true)
                  }}
                >
                  {t('departures.start')}
                </button>
              )}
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

      {assets.data && <AssetsCard employeeId={e.id} assets={assets.data} canAdd={!left} />}

      {e.notes && (
        <section className="card">
          <h2>{t('agents.form.notes')}</h2>
          <p style={{ margin: 0, whiteSpace: 'pre-wrap' }}>{e.notes}</p>
        </section>
      )}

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
        title={t('departures.startTitle', { name: e.fullName })}
        subtitle={t('departures.startHint')}
        submitLabel={t('departures.start')}
        submitting={openDeparture.isPending}
        danger
        onClose={() => setLeaving(false)}
        onSubmit={() =>
          openDeparture.mutate(
            { lastDay: leftOn, reason: leaveReason.trim() || null },
            {
              onSuccess: (file) => navigate(`/departures/${file.id}`),
              onError: (err) =>
                setLeaveError(
                  err instanceof ApiError && err.code === 'departure_open'
                    ? t('departures.errors.departure_open')
                    : err instanceof ApiError && err.status === 400
                      ? t('employees.errors.leftOn')
                      : t('common.saveError'),
                ),
            },
          )
        }
      >
        {leaveError && (
          <p className="notice" role="alert">
            {leaveError}
          </p>
        )}
        <label className="field">
          <span>{t('employees.leftOnLabel')}</span>
          <input type="date" required min={e.hiredOn} value={leftOn} onChange={(ev) => setLeftOn(ev.target.value)} />
        </label>
        <label className="field">
          <span>{t('departures.reason')}</span>
          <textarea dir="auto" maxLength={1000} rows={2} value={leaveReason} onChange={(ev) => setLeaveReason(ev.target.value)} />
        </label>
      </Dialog>

      <Dialog
        open={rejecting !== null}
        title={t('leave.rejectTitle', { name: e.fullName })}
        submitLabel={t('leave.reject')}
        submitting={review.isPending}
        danger
        onClose={() => setRejecting(null)}
        onSubmit={() => {
          if (!rejecting || !note.trim()) return
          review.mutate(
            { id: rejecting, action: 'reject', note: note.trim() },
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
          <span>{t('leave.rejectReason')}</span>
          <textarea required maxLength={500} value={note} onChange={(ev) => setNote(ev.target.value)} />
        </label>
      </Dialog>
    </>
  )
}
