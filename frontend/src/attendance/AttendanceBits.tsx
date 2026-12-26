import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { weekDays } from '../calendar/api'
import { formatDate } from '../lib/format'
import { amountOf, clock, duration, matterText, span, weekday } from './text'
import type { AttendanceMatter, AttendanceRow, ScheduleRow } from './types'

export function DayName({ day }: { day: string }) {
  const { i18n } = useTranslation()
  return (
    <>
      {weekday(day, i18n.language)}
      <small className="muted" style={{ display: 'block' }}>
        {formatDate(day, i18n.language)}
      </small>
    </>
  )
}

/** What happened on a day besides the times: lateness, absence, leave, and what was decided. */
export function DayNotes({ row }: { row: AttendanceRow }) {
  const { t } = useTranslation()
  const happened: AttendanceMatter[] = [
    ...(row.state === 'Absent' ? (['Absence'] as const) : []),
    ...(['Late', 'EarlyLeave', 'Overtime'] as const).filter((m) => amountOf(row, m) !== null),
  ]
  return (
    <div className="stack-sm">
      {row.state === 'OnLeave' && row.leave && <span className="pill info">{t(`leave.types.${row.leave}`)}</span>}
      {row.state === 'Holiday' && <span className="pill muted">{t('attendance.states.Holiday')}</span>}
      {row.state === 'Off' && <span className="muted">{t('attendance.states.Off')}</span>}
      {row.state === 'Expected' && <span className="muted">{t('attendance.states.Expected')}</span>}
      {row.missingCheckOut && <span className="pill warn">{t('attendance.missingCheckOut')}</span>}
      {happened.map((m) => {
        const status = row.requests.find((r) => r.matter === m)?.status
        const tone = status === 'Approved' ? 'ok' : status === 'Rejected' ? 'rejected' : m === 'Overtime' ? 'muted' : 'warn'
        return (
          <span key={m} className={`pill ${tone}`}>
            {matterText(t, row, m)}
            {status && ` · ${t(`attendance.statuses.${status}`)}`}
          </span>
        )
      })}
      {row.requests
        .filter((r) => r.matter === 'Correction')
        .map((r) => (
          <span key={r.id} className={`pill ${r.status === 'Approved' ? 'ok' : r.status === 'Rejected' ? 'rejected' : 'info'}`}>
            {t('attendance.matters.Correction')} · {t(`attendance.statuses.${r.status}`)}
          </span>
        ))}
      {row.enteredBy && (
        <small className="muted">
          {t('attendance.enteredBy', { name: row.enteredBy })} · <bdi>{row.note}</bdi>
        </small>
      )}
      {row.requests
        .filter((r) => r.decisionNote)
        .map((r) => (
          <small key={r.id} className="muted">
            {r.decidedBy}: <bdi>{r.decisionNote}</bdi>
          </small>
        ))}
    </div>
  )
}

export function AttendanceTable({ rows, actions }: { rows: AttendanceRow[]; actions: (row: AttendanceRow) => ReactNode }) {
  const { t } = useTranslation()
  if (rows.length === 0) return <p className="empty">{t('attendance.noDays')}</p>
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('attendance.cols.day')}</th>
            <th>{t('attendance.cols.shift')}</th>
            <th>{t('attendance.cols.in')}</th>
            <th>{t('attendance.cols.out')}</th>
            <th className="hide-sm">{t('attendance.cols.break')}</th>
            <th className="hide-sm">{t('attendance.cols.worked')}</th>
            <th>{t('attendance.cols.notes')}</th>
            <th>
              <span className="sr-only">{t('common.actions')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.day}>
              <td>
                <DayName day={r.day} />
              </td>
              <td>{r.shift ? span(r.shift.startsAt, r.shift.endsAt) : '—'}</td>
              <td>{r.checkedInAt ? clock(r.checkedInAt) : '—'}</td>
              <td>{r.checkedOutAt ? clock(r.checkedOutAt) : '—'}</td>
              <td className="hide-sm">{r.breakMinutes > 0 ? duration(t, r.breakMinutes) : '—'}</td>
              <td className="hide-sm">{r.workedMinutes !== null ? duration(t, r.workedMinutes) : '—'}</td>
              <td>
                <DayNotes row={r} />
              </td>
              <td className="act">{actions(r)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** The week's shifts, one line per day worked. */
export function ScheduleLines({ schedule }: { schedule: ScheduleRow }) {
  const { t } = useTranslation()
  const days = weekDays.flatMap((day) => schedule.days.filter((d) => d.day === day))
  if (days.length === 0) return <p className="muted">{t('attendance.schedule.noShifts')}</p>
  return (
    <ul className="plain-list">
      {days.map((d) => (
        <li key={d.day}>
          {t(`settings.days.${d.day}`)}: {span(d.startsAt, d.endsAt)}
        </li>
      ))}
      <li className="muted">{t('attendance.schedule.break', { time: duration(t, schedule.breakMinutes) })}</li>
    </ul>
  )
}
