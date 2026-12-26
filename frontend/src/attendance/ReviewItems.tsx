import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../components/Dialog'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'
import { useDecideAttendance, useEnterTimes } from './api'
import { clock, matterText, span } from './text'
import TimesDialog from './TimesDialog'
import type { AttendanceMatter, AttendanceRow } from './types'

/** What a manager still has to decide about one of their employee's days, with the buttons to do it. */
export default function ReviewItems({ employeeId, employee, row }: { employeeId: string; employee: string; row: AttendanceRow }) {
  const { t } = useTranslation()
  const decide = useDecideAttendance()
  const enter = useEnterTimes()
  const [refusing, setRefusing] = useState<AttendanceMatter | null>(null)
  const [entering, setEntering] = useState(false)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const matters = [...new Set([...row.undecided, ...row.requests.filter((r) => r.status === 'Pending').map((r) => r.matter)])]
  const asked = (matter: AttendanceMatter) => row.requests.find((r) => r.matter === matter && r.status === 'Pending')
  const byCode = (err: unknown) => (err instanceof ApiError && err.code === 'already_decided' ? t('attendance.errors.alreadyDecided') : null)

  return (
    <div className="stack-sm">
      {matters.map((matter) => {
        const request = asked(matter)
        const label = `${employee} · ${matterText(t, row, matter)}`
        return (
          <div key={matter}>
            <b>{matterText(t, row, matter)}</b>
            {request?.checkedInAt && (
              <span>
                {' '}
                {request.checkedOutAt ? span(request.checkedInAt, request.checkedOutAt) : clock(request.checkedInAt)}
              </span>
            )}
            <small className="muted" style={{ display: 'block' }}>
              {request?.excuse ? <bdi>{request.excuse}</bdi> : t('attendance.noExcuse')}
            </small>
            <span className="inline-actions">
              <button
                type="button"
                className="btn sm primary"
                aria-label={`${t('attendance.accept')} · ${label}`}
                disabled={decide.isPending}
                onClick={() => {
                  setError(null)
                  decide.mutate({ employeeId, day: row.day, matter, approve: true }, { onError: (e) => setError(byCode(e) ?? t('common.saveError')) })
                }}
              >
                {t('attendance.accept')}
              </button>
              <button
                type="button"
                className="btn sm"
                aria-label={`${t('attendance.refuse')} · ${label}`}
                onClick={() => {
                  setError(null)
                  setProblem(null)
                  setNote('')
                  setRefusing(matter)
                }}
              >
                {t('attendance.refuse')}
              </button>
            </span>
          </div>
        )
      })}
      {row.missingCheckOut && !asked('Correction') && (
        <button type="button" className="btn sm" aria-label={`${t('attendance.enter')} · ${employee}`} onClick={() => setEntering(true)}>
          {t('attendance.enter')}
        </button>
      )}
      {error && (
        <small className="notice" role="alert">
          {error}
        </small>
      )}

      <Dialog
        open={refusing !== null}
        title={t('attendance.refuseTitle')}
        subtitle={refusing ? `${employee} · ${matterText(t, row, refusing)}` : undefined}
        submitLabel={t('attendance.refuse')}
        danger
        submitting={decide.isPending}
        problem={problem}
        onClose={() => setRefusing(null)}
        onSubmit={() => {
          if (!refusing) return
          setProblem(null)
          decide.mutate(
            { employeeId, day: row.day, matter: refusing, approve: false, note: note.trim() },
            {
              onSuccess: () => setRefusing(null),
              onError: (err) => {
                const text = byCode(err)
                setProblem(text ? { text } : refused(err, t))
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('attendance.reason')}</span>
          {/* Whoever wrote an excuse is told why it wasn't enough. */}
          <textarea name="note" required={!!refusing && !!asked(refusing)} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </Dialog>
      {entering && (
        <TimesDialog
          row={row}
          title={t('attendance.enterTitle', { name: employee })}
          hint={t('attendance.enterHint')}
          submitLabel={t('common.save')}
          submitting={enter.isPending}
          onSubmit={(times, fail) => enter.mutate({ employeeId, day: row.day, times }, { onSuccess: () => setEntering(false), onError: fail })}
          onClose={() => setEntering(false)}
        />
      )}
    </div>
  )
}
