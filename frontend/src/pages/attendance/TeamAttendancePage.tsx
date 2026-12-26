import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useTeamAttendance } from '../../attendance/api'
import { DayName, DayNotes } from '../../attendance/AttendanceBits'
import ReviewItems from '../../attendance/ReviewItems'
import { clock, span } from '../../attendance/text'
import QueryState from '../../components/QueryState'

/** A manager's employees today, and the days that wait for their decision (R09-01). */
export default function TeamAttendancePage() {
  const { t } = useTranslation()
  const team = useTeamAttendance()
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('attendance.team')}</h1>
          <p>{t('attendance.teamHint')}</p>
        </div>
      </div>
      <QueryState query={team}>
        {({ members, review }) =>
          members.length === 0 ? (
            <section className="card">
              <p className="empty">{t('attendance.noTeam')}</p>
            </section>
          ) : (
            <>
              <section className="card" aria-labelledby="att-now">
                <h2 id="att-now">{t('attendance.today')}</h2>
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('attendance.cols.employee')}</th>
                        <th>{t('attendance.cols.shift')}</th>
                        <th>{t('attendance.cols.in')}</th>
                        <th>{t('attendance.cols.out')}</th>
                        <th>{t('attendance.cols.notes')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {members.map((m) => (
                        <tr key={m.id}>
                          <td>
                            <Link to={`/attendance/employees/${m.id}`}>
                              <b>{m.fullName}</b>
                            </Link>
                            <small className="muted" style={{ display: 'block' }}>
                              {m.jobTitle}
                            </small>
                          </td>
                          <td>{m.today?.shift ? span(m.today.shift.startsAt, m.today.shift.endsAt) : '—'}</td>
                          <td>{m.today?.checkedInAt ? clock(m.today.checkedInAt) : '—'}</td>
                          <td>{m.today?.checkedOutAt ? clock(m.today.checkedOutAt) : '—'}</td>
                          <td>{m.hasSchedule ? m.today && <DayNotes row={m.today} /> : <span className="pill warn">{t('attendance.schedule.missing')}</span>}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </section>
              <section className="card" aria-labelledby="att-review">
                <h2 id="att-review">{t('attendance.review')}</h2>
                {review.length === 0 ? (
                  <p className="empty">{t('attendance.nothingToReview')}</p>
                ) : (
                  <div className="table-wrap">
                    <table className="data">
                      <thead>
                        <tr>
                          <th>{t('attendance.cols.employee')}</th>
                          <th>{t('attendance.cols.day')}</th>
                          <th className="hide-sm">{t('attendance.cols.shift')}</th>
                          <th className="hide-sm">{t('attendance.cols.times')}</th>
                          <th>{t('attendance.cols.decide')}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {review.map((r) => (
                          <tr key={`${r.employeeId}-${r.day.day}`}>
                            <td>
                              <Link to={`/attendance/employees/${r.employeeId}?month=${r.day.day.slice(0, 7)}`}>
                                <b>{r.employee}</b>
                              </Link>
                            </td>
                            <td>
                              <DayName day={r.day.day} />
                            </td>
                            <td className="hide-sm">{r.day.shift ? span(r.day.shift.startsAt, r.day.shift.endsAt) : '—'}</td>
                            <td className="hide-sm">
                              {r.day.checkedInAt ? (r.day.checkedOutAt ? span(r.day.checkedInAt, r.day.checkedOutAt) : clock(r.day.checkedInAt)) : '—'}
                              {r.day.missingCheckOut && (
                                <div>
                                  <span className="pill warn">{t('attendance.missingCheckOut')}</span>
                                </div>
                              )}
                            </td>
                            <td>
                              <ReviewItems employeeId={r.employeeId} employee={r.employee} row={r.day} />
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </section>
            </>
          )
        }
      </QueryState>
    </>
  )
}
