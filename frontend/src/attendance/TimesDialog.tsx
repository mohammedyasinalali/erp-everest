import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../components/Dialog'
import type { FormProblem } from '../components/Form'
import { formatDate } from '../lib/format'
import { refused } from '../lib/refusal'
import { clock } from './text'
import type { AttendanceRow, TimesInput } from './types'

const nextDay = (iso: string) => new Date(Date.parse(`${iso}T00:00:00Z`) + 86_400_000).toISOString().slice(0, 10)

/**
 * A day's times typed by hand: an employee asking to correct them, or their manager entering them. A check-out at or
 * before the check-in is on the next day.
 */
export default function TimesDialog({
  row,
  title,
  hint,
  submitLabel,
  submitting,
  onSubmit,
  onClose,
}: {
  /** Mounted per day, so the fields start from its times. */
  row: AttendanceRow
  title: string
  hint: string
  submitLabel: string
  submitting: boolean
  onSubmit: (times: TimesInput, fail: (err: unknown) => void) => void
  onClose: () => void
}) {
  const { t, i18n } = useTranslation()
  const [checkIn, setCheckIn] = useState(row.checkedInAt ? clock(row.checkedInAt) : row.shift ? clock(row.shift.startsAt) : '')
  const [checkOut, setCheckOut] = useState(row.checkedOutAt ? clock(row.checkedOutAt) : '')
  const [breakMinutes, setBreakMinutes] = useState(String(row.breakMinutes))
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    setProblem(null)
    onSubmit(
      {
        checkedInAt: `${row.day}T${checkIn}:00`,
        checkedOutAt: checkOut ? `${checkOut <= checkIn ? nextDay(row.day) : row.day}T${checkOut}:00` : null,
        breakMinutes: Number(breakMinutes),
        note: note.trim(),
      },
      (err) =>
        setProblem(
          refused(err, t, {
            checkedInAt: t('attendance.errors.checkedInAt'),
            checkedOutAt: t('attendance.errors.checkedOutAt'),
            breakMinutes: t('attendance.errors.breakMinutes'),
          }),
        ),
    )
  }

  return (
    <Dialog
      open
      title={title}
      subtitle={`${formatDate(row.day, i18n.language, { withYear: true })} · ${hint}`}
      submitLabel={submitLabel}
      submitting={submitting}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <div className="field-row">
        <label className="field">
          <span>{t('attendance.cols.in')}</span>
          <input name="checkedInAt" type="time" required value={checkIn} onChange={(e) => setCheckIn(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('attendance.cols.out')}</span>
          <input name="checkedOutAt" type="time" value={checkOut} onChange={(e) => setCheckOut(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('attendance.breakMinutes')}</span>
        <input name="breakMinutes" type="number" required min={0} max={240} step={1} value={breakMinutes} onChange={(e) => setBreakMinutes(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('attendance.reason')}</span>
        <textarea name="note" required maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
