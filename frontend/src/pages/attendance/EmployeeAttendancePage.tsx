import { useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useEmployeeAttendance, useEnterTimes } from '../../attendance/api'
import { AttendanceTable, ScheduleLines } from '../../attendance/AttendanceBits'
import ReviewItems from '../../attendance/ReviewItems'
import ScheduleDialog from '../../attendance/ScheduleDialog'
import TimesDialog from '../../attendance/TimesDialog'
import type { AttendanceRow } from '../../attendance/types'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, todayIso } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'

/** One employee's shifts, with the earlier ones, and their month: for whoever decides on it (R09-01). */
export default function EmployeeAttendancePage() {
  const { t, i18n } = useTranslation()
  const { id = '' } = useParams()
  const [params, setParams] = useSearchParams()
  const month = /^\d{4}-\d{2}$/.test(params.get('month') ?? '') ? params.get('month')! : todayIso().slice(0, 7)
  const query = useEmployeeAttendance(id, month)
  const enter = useEnterTimes()
  const [scheduling, setScheduling] = useState(false)
  const [entering, setEntering] = useState<AttendanceRow | null>(null)

  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/attendance/team">{t('attendance.team')}</Link>
        <span aria-hidden="true">›</span>
        <span>{query.data?.fullName}</span>
      </nav>
      <QueryState query={query}>
        {(data) => {
          const current = data.schedules.find((s) => s.effectiveFrom <= data.today)
          return (
            <>
              <div className="page-head">
                <div>
                  <h1>{data.fullName}</h1>
                  <p>
                    {data.jobTitle} · {t(`departments.${data.department}`)}
                  </p>
                </div>
                <div className="actions">
                  <button type="button" className="btn primary" onClick={() => setScheduling(true)}>
                    {data.schedules.length > 0 ? t('attendance.schedule.change') : t('attendance.schedule.set')}
                  </button>
                </div>
              </div>
              <section className="card" aria-labelledby="att-shifts">
                <h2 id="att-shifts">{t('attendance.schedule.heading')}</h2>
                {data.schedules.length === 0 && <p className="empty">{t('attendance.schedule.missing')}</p>}
                {data.schedules.map((s) => (
                  <details key={s.id} open={s === current || s.effectiveFrom > data.today}>
                    <summary>
                      {t('attendance.schedule.since', { date: formatDate(s.effectiveFrom, i18n.language, { withYear: true }) })}
                      {s === current && <> · {t('attendance.schedule.current')}</>}
                      {s.setBy && <small className="muted"> · {s.setBy}</small>}
                    </summary>
                    <ScheduleLines schedule={s} />
                  </details>
                ))}
              </section>
              <section className="card" aria-labelledby="att-month">
                <div className="pane-head">
                  <h2 id="att-month" style={{ margin: 0 }}>
                    {t('attendance.month')}
                  </h2>
                  <label className="field pane-end">
                    <span className="sr-only">{t('attendance.month')}</span>
                    <input type="month" value={month} max={data.today.slice(0, 7)} onChange={(e) => e.target.value && setParams({ month: e.target.value })} />
                  </label>
                </div>
                <AttendanceTable
                  rows={data.days}
                  actions={(row) => (
                    <>
                      <ReviewItems employeeId={data.id} employee={data.fullName} row={row} />
                      {!row.missingCheckOut && (
                        <button type="button" className="btn sm" aria-label={t('attendance.enterDay', { day: formatDate(row.day, i18n.language) })} onClick={() => setEntering(row)}>
                          {row.checkedInAt ? t('attendance.edit') : t('attendance.enter')}
                        </button>
                      )}
                    </>
                  )}
                />
              </section>
              {scheduling && (
                <ScheduleDialog employeeId={data.id} employee={data.fullName} today={data.today} base={data.schedules[0]} onClose={() => setScheduling(false)} />
              )}
              {entering && (
                <TimesDialog
                  row={entering}
                  title={t('attendance.enterTitle', { name: data.fullName })}
                  hint={t('attendance.enterHint')}
                  submitLabel={t('common.save')}
                  submitting={enter.isPending}
                  onSubmit={(times, fail) => enter.mutate({ employeeId: data.id, day: entering.day, times }, { onSuccess: () => setEntering(null), onError: fail })}
                  onClose={() => setEntering(null)}
                />
              )}
            </>
          )
        }}
      </QueryState>
    </>
  )
}
