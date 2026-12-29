import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { weekDays, type DayOfWeek } from '../calendar/api'
import Dialog from '../components/Dialog'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'
import { useSaveSchedule } from './api'
import { clock } from './text'
import type { ScheduleRow } from './types'

type Times = { startsAt: string; endsAt: string }

/** An employee's weekly shifts from a day on. The days before it keep the shifts they had. */
export default function ScheduleDialog({
  employeeId,
  employee,
  today,
  base,
  onClose,
}: {
  employeeId: string
  employee: string
  today: string
  /** The shifts to start from: the latest ones set. */
  base: ScheduleRow | undefined
  onClose: () => void
}) {
  const { t } = useTranslation()
  const save = useSaveSchedule(employeeId)
  const [from, setFrom] = useState(today)
  const [breakMinutes, setBreakMinutes] = useState(String(base?.breakMinutes ?? 60))
  const [days, setDays] = useState<Partial<Record<DayOfWeek, Times>>>(() =>
    Object.fromEntries((base?.days ?? []).map((d) => [d.day, { startsAt: clock(d.startsAt), endsAt: clock(d.endsAt) }])),
  )
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function toggle(day: DayOfWeek, on: boolean) {
    const { [day]: _, ...rest } = days
    // A day added starts with the times of the one before it, so a regular week is typed once.
    const before = weekDays.slice(0, weekDays.indexOf(day)).reverse().find((d) => days[d])
    setDays(on ? { ...days, [day]: before ? days[before] : { startsAt: '09:00', endsAt: '18:00' } } : rest)
  }

  const set = (day: DayOfWeek, change: Partial<Times>) => setDays({ ...days, [day]: { ...days[day]!, ...change } })

  return (
    <Dialog
      open
      title={t('attendance.schedule.title', { name: employee })}
      subtitle={t('attendance.schedule.hint')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onClose={onClose}
      onSubmit={() => {
        setProblem(null)
        save.mutate(
          {
            effectiveFrom: from,
            breakMinutes: Number(breakMinutes),
            days: weekDays.flatMap((day) => (days[day] ? [{ day, startsAt: `${days[day].startsAt}:00`, endsAt: `${days[day].endsAt}:00` }] : [])),
          },
          {
            onSuccess: onClose,
            onError: (err) =>
              setProblem(
                err instanceof ApiError && err.code === 'changed'
                  ? { text: t('attendance.errors.changed') }
                  : refused(err, t, {
                      effectiveFrom: t('attendance.errors.effectiveFrom'),
                      days: t('attendance.errors.days'),
                      breakMinutes: t('attendance.errors.breakShift'),
                    }),
              ),
          },
        )
      }}
    >
      <div className="field-row">
        <label className="field">
          <span>{t('attendance.schedule.from')}</span>
          <input name="effectiveFrom" type="date" required min={today} value={from} onChange={(e) => setFrom(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('attendance.breakMinutes')}</span>
          <input name="breakMinutes" type="number" required min={0} max={240} step={1} value={breakMinutes} onChange={(e) => setBreakMinutes(e.target.value)} />
        </label>
      </div>
      <fieldset className="field">
        <legend>{t('attendance.schedule.days')}</legend>
        {weekDays.map((day) => {
          const name = t(`settings.days.${day}`)
          const times = days[day]
          return (
            <div key={day} className="shift-row">
              <label>
                <input type="checkbox" name="days" checked={!!times} onChange={(e) => toggle(day, e.target.checked)} />
                {name}
              </label>
              {times ? (
                <>
                  <input type="time" required aria-label={t('attendance.schedule.startOf', { day: name })} value={times.startsAt} onChange={(e) => set(day, { startsAt: e.target.value })} />
                  <input type="time" required aria-label={t('attendance.schedule.endOf', { day: name })} value={times.endsAt} onChange={(e) => set(day, { endsAt: e.target.value })} />
                </>
              ) : (
                <span className="muted">{t('attendance.states.Off')}</span>
              )}
            </div>
          )
        })}
      </fieldset>
    </Dialog>
  )
}
