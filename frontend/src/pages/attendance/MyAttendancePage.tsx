import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAskCorrection, useExcuse, useMyAttendance, usePress, type AttendanceButton } from '../../attendance/api'
import { AttendanceTable, DayNotes, ScheduleLines } from '../../attendance/AttendanceBits'
import { amountOf, clock, matterText, span } from '../../attendance/text'
import TimesDialog from '../../attendance/TimesDialog'
import type { AttendanceMatter, AttendanceRow, AttendanceStep } from '../../attendance/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, todayIso } from '../../lib/format'
import { refused } from '../../lib/refusal'

const buttons: Record<AttendanceStep, AttendanceButton[]> = {
  CheckIn: ['check-in'],
  Working: ['check-out', 'break/start'],
  OnBreak: ['break/end', 'check-out'],
  Done: [],
}

/** Days further back than this are closed to excuses and corrections, as on the server. */
const daysBack = 31

/** An employee's own attendance (R09-01): the day's buttons, their shifts, and the month with what to explain. */
export default function MyAttendancePage() {
  const { t, i18n } = useTranslation()
  const [params, setParams] = useSearchParams()
  const month = /^\d{4}-\d{2}$/.test(params.get('month') ?? '') ? params.get('month')! : todayIso().slice(0, 7)
  const mine = useMyAttendance(month)
  const press = usePress()
  const correct = useAskCorrection()
  const [explaining, setExplaining] = useState<{ row: AttendanceRow; matter: AttendanceMatter } | null>(null)
  const [correcting, setCorrecting] = useState<AttendanceRow | null>(null)
  const noRecord = mine.error instanceof ApiError && mine.error.code === 'no_employee_record'

  const open = (row: AttendanceRow, today: string) => Date.parse(today) - Date.parse(row.day) <= daysBack * 86_400_000

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('attendance.mine')}</h1>
          <p>{t('attendance.trial')}</p>
        </div>
      </div>
      {noRecord ? (
        <section className="card">
          <p className="empty">{t('attendance.noRecord')}</p>
        </section>
      ) : (
        <QueryState query={mine}>
          {(data) => (
            <>
              <div className="grid-2">
                <section className="card" aria-labelledby="att-today">
                  <h2 id="att-today">{t(`attendance.steps.${data.step}`)}</h2>
                  {data.current && (
                    <>
                      <p>
                        {formatDate(data.current.day, i18n.language)}
                        {data.current.shift && <> · {t('attendance.shift', { time: span(data.current.shift.startsAt, data.current.shift.endsAt) })}</>}
                      </p>
                      {data.current.checkedInAt && (
                        <p>
                          {t('attendance.inAt', { time: clock(data.current.checkedInAt) })}
                          {data.current.checkedOutAt && <> · {t('attendance.outAt', { time: clock(data.current.checkedOutAt) })}</>}
                          {data.current.breakStartedAt && <> · {t('attendance.breakSince', { time: clock(data.current.breakStartedAt) })}</>}
                        </p>
                      )}
                      {data.current.state !== 'Expected' && <DayNotes row={data.current} />}
                    </>
                  )}
                  {press.isError && (
                    <p className="notice" role="alert">
                      {press.error instanceof ApiError && press.error.status === 409 ? t('attendance.errors.pressed') : t('common.saveError')}
                    </p>
                  )}
                  <div className="inline-actions" style={{ display: 'flex', margin: '14px 0 0' }}>
                    {buttons[data.step].map((b, i) => (
                      <button key={b} type="button" className={i === 0 ? 'btn primary' : 'btn'} disabled={press.isPending} onClick={() => press.mutate(b)}>
                        {t(`attendance.buttons.${b}`)}
                      </button>
                    ))}
                  </div>
                </section>
                <section className="card" aria-labelledby="att-shifts">
                  <h2 id="att-shifts">{t('attendance.schedule.mine')}</h2>
                  {data.schedule ? <ScheduleLines schedule={data.schedule} /> : <p className="muted">{t('attendance.schedule.none')}</p>}
                  {data.nextSchedule && (
                    <>
                      <h3>{t('attendance.schedule.next', { date: formatDate(data.nextSchedule.effectiveFrom, i18n.language) })}</h3>
                      <ScheduleLines schedule={data.nextSchedule} />
                    </>
                  )}
                </section>
              </div>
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
                  actions={(row) =>
                    open(row, data.today) && (
                      <span className="inline-actions">
                        {[...row.undecided, ...(amountOf(row, 'Overtime') !== null ? (['Overtime'] as const) : [])]
                          .filter((m) => row.requests.every((r) => r.matter !== m))
                          .map((m) => (
                            <button key={m} type="button" className="btn sm" onClick={() => setExplaining({ row, matter: m })}>
                              {t(m === 'Overtime' ? 'attendance.claimOvertime' : `attendance.explain.${m}`)}
                            </button>
                          ))}
                        {['Present', 'Absent'].includes(row.state) && row.requests.every((r) => r.matter !== 'Correction' || r.status !== 'Pending') && (
                          <button type="button" className="btn sm" aria-label={t('attendance.correctDay', { day: formatDate(row.day, i18n.language) })} onClick={() => setCorrecting(row)}>
                            {t('attendance.correct')}
                          </button>
                        )}
                      </span>
                    )
                  }
                />
              </section>
            </>
          )}
        </QueryState>
      )}
      {explaining && <ExcuseDialog {...explaining} onClose={() => setExplaining(null)} />}
      {correcting && (
        <TimesDialog
          row={correcting}
          title={t('attendance.correctTitle')}
          hint={t('attendance.correctHint')}
          submitLabel={t('attendance.send')}
          submitting={correct.isPending}
          onSubmit={(times, fail) => correct.mutate({ day: correcting.day, times }, { onSuccess: () => setCorrecting(null), onError: fail })}
          onClose={() => setCorrecting(null)}
        />
      )}
    </>
  )
}

function ExcuseDialog({ row, matter, onClose }: { row: AttendanceRow; matter: AttendanceMatter; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const send = useExcuse()
  const [excuse, setExcuse] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t(matter === 'Overtime' ? 'attendance.claimOvertime' : `attendance.explain.${matter}`)}
      subtitle={`${formatDate(row.day, i18n.language)} · ${matterText(t, row, matter)}`}
      submitLabel={t('attendance.send')}
      submitting={send.isPending}
      problem={problem}
      onClose={onClose}
      onSubmit={() => {
        setProblem(null)
        send.mutate(
          { day: row.day, matter, excuse: excuse.trim() },
          {
            onSuccess: onClose,
            onError: (err) =>
              setProblem(err instanceof ApiError && err.code === 'already_asked' ? { text: t('attendance.errors.alreadyDecided') } : refused(err, t)),
          },
        )
      }}
    >
      <label className="field">
        <span>{t('attendance.reason')}</span>
        <textarea name="excuse" required maxLength={500} value={excuse} onChange={(e) => setExcuse(e.target.value)} />
      </label>
    </Dialog>
  )
}
