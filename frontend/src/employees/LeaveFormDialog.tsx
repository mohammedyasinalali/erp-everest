import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../components/Dialog'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { todayIso } from '../lib/format'
import { refused } from '../lib/refusal'
import { useCalendar, workingDaysBetween } from '../calendar/api'
import { leaveTypes, type LeaveInput, type LeaveType } from './types'

/**
 * Leave dates form. Used by staff asking for leave (future dates only) and by admins recording
 * leave for someone (any dates, approved straight away).
 */
export default function LeaveFormDialog({
  open,
  title,
  subtitle,
  submitLabel,
  allowPast,
  submitting,
  onSubmit,
  onClose,
}: {
  open: boolean
  title: string
  subtitle?: string
  submitLabel: string
  allowPast?: boolean
  submitting?: boolean
  onSubmit: (input: LeaveInput, fail: (err: unknown) => void) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const [type, setType] = useState<LeaveType>('Annual')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      const start = todayIso()
      setType('Annual')
      setFrom(start)
      setTo(start)
      setReason('')
      setProblem(null)
    }
  }

  // Counted with the company's days off and public holidays, like the server does.
  const calendar = useCalendar()
  const days = workingDaysBetween(from, to, calendar.data)

  function fail(err: unknown) {
    if (err instanceof ApiError && err.code === 'leave_overlap') setProblem({ fields: { startsOn: t('leave.errors.overlap') } })
    else setProblem(refused(err, t, { startsOn: t('leave.errors.startsOn'), endsOn: t('leave.errors.endsOn'), leave: t('leave.errors.left') }))
  }

  function submit() {
    setProblem(null)
    onSubmit({ type, startsOn: from, endsOn: to, reason: reason.trim() || null }, fail)
  }

  return (
    <Dialog
      open={open}
      title={title}
      subtitle={subtitle}
      submitLabel={submitLabel}
      submitting={submitting}
      check={() => ({ startsOn: from && to >= from && days === 0 && t('leave.errors.weekend') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('leave.cols.type')}</span>
        <select name="type" value={type} onChange={(e) => setType(e.target.value as LeaveType)}>
          {leaveTypes.map((lt) => (
            <option key={lt} value={lt}>
              {t(`leave.types.${lt}`)}
            </option>
          ))}
        </select>
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('leave.from')}</span>
          <input
            name="startsOn"
            type="date"
            required
            min={allowPast ? undefined : todayIso()}
            value={from}
            onChange={(e) => {
              setFrom(e.target.value)
              if (to < e.target.value) setTo(e.target.value)
            }}
          />
        </label>
        <label className="field">
          <span>{t('leave.to')}</span>
          <input name="endsOn" type="date" required min={from} value={to} onChange={(e) => setTo(e.target.value)} />
        </label>
      </div>
      <p className="muted" style={{ margin: '-4px 0 14px', fontSize: 14 }} aria-live="polite">
        {t('leave.workingDays', { count: days })}
      </p>
      <label className="field">
        <span>{t('leave.reason')}</span>
        <textarea name="reason" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
