import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { useAddHoliday, useCalendar, useDeleteHoliday, useSetWeekend, weekDays, type DayOfWeek } from '../calendar/api'
import QueryState from '../components/QueryState'
import { formatDate, todayIso } from '../lib/format'

/** Company settings. For now: the work calendar (weekly days off and public holidays). */
export default function SettingsPage() {
  const { t } = useTranslation()
  const calendar = useCalendar()

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('nav.settings')}</h1>
          <p>{t('settings.subtitle')}</p>
        </div>
      </div>
      <QueryState query={calendar}>
        {(c) => (
          <>
            {!c.canEdit && (
              <p className="notice" role="note">
                {t('settings.readOnly')}
              </p>
            )}
            <WeekendCard weekend={c.weekendDays} canEdit={c.canEdit} />
            <HolidaysCard holidays={c.holidays} canEdit={c.canEdit} />
          </>
        )}
      </QueryState>
    </>
  )
}

function WeekendCard({ weekend, canEdit }: { weekend: DayOfWeek[]; canEdit: boolean }) {
  const { t } = useTranslation()
  const save = useSetWeekend()
  const [days, setDays] = useState<DayOfWeek[]>(weekend)
  const [saved, setSaved] = useState(false)
  const changed = [...days].sort().join() !== [...weekend].sort().join()
  const allOff = days.length >= 7

  function toggle(day: DayOfWeek) {
    setSaved(false)
    setDays((current) => (current.includes(day) ? current.filter((d) => d !== day) : [...current, day]))
  }

  return (
    <section className="card">
      <h2>{t('settings.weekend.title')}</h2>
      <p className="muted" style={{ marginTop: 0 }}>
        {t('settings.weekend.subtitle')}
      </p>
      <div className="filters" role="group" aria-label={t('settings.weekend.title')} style={{ marginBottom: 16 }}>
        {weekDays.map((day) => (
          <button
            key={day}
            type="button"
            aria-pressed={days.includes(day)}
            disabled={!canEdit}
            onClick={() => toggle(day)}
          >
            {t(`settings.days.${day}`)}
          </button>
        ))}
      </div>
      {allOff && (
        <p className="notice" role="alert">
          {t('settings.weekend.allOff')}
        </p>
      )}
      {save.isError && (
        <p className="notice" role="alert">
          {t('common.saveError')}
        </p>
      )}
      {canEdit && (
        <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
          <button
            type="button"
            className="btn primary"
            disabled={!changed || allOff || save.isPending}
            onClick={() => save.mutate(days, { onSuccess: () => setSaved(true) })}
          >
            {t('common.save')}
          </button>
          {saved && !changed && (
            <span className="muted" role="status">
              {t('settings.weekend.saved')}
            </span>
          )}
        </div>
      )}
    </section>
  )
}

function HolidaysCard({ holidays, canEdit }: { holidays: { id: string; name: string; startsOn: string; endsOn: string }[]; canEdit: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const add = useAddHoliday()
  const remove = useDeleteHoliday()
  const [name, setName] = useState('')
  const [from, setFrom] = useState(todayIso())
  const [to, setTo] = useState(todayIso())
  const [error, setError] = useState<string | null>(null)

  function submit(e: FormEvent) {
    e.preventDefault()
    if (!name.trim()) return setError(t('settings.holidays.nameRequired'))
    if (to < from) return setError(t('leave.errors.order'))
    setError(null)
    add.mutate(
      { name: name.trim(), startsOn: from, endsOn: to },
      {
        onSuccess: () => setName(''),
        onError: () => setError(t('settings.holidays.invalid')),
      },
    )
  }

  return (
    <section className="card">
      <h2>{t('settings.holidays.title')}</h2>
      <p className="muted" style={{ marginTop: 0 }}>
        {t('settings.holidays.subtitle')}
      </p>

      {canEdit && (
        <form onSubmit={submit} style={{ marginBottom: 18 }}>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          <div className="holiday-form">
            <label className="field">
              <span>{t('settings.holidays.name')}</span>
              <input maxLength={120} value={name} placeholder={t('settings.holidays.namePlaceholder')} onChange={(e) => setName(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('leave.from')}</span>
              <input
                type="date"
                required
                value={from}
                onChange={(e) => {
                  setFrom(e.target.value)
                  if (to < e.target.value) setTo(e.target.value)
                }}
              />
            </label>
            <label className="field">
              <span>{t('leave.to')}</span>
              <input type="date" required min={from} value={to} onChange={(e) => setTo(e.target.value)} />
            </label>
            <button type="submit" className="btn primary" disabled={add.isPending}>
              + {t('settings.holidays.add')}
            </button>
          </div>
        </form>
      )}

      {holidays.length === 0 ? (
        <p className="empty">{t('settings.holidays.none')}</p>
      ) : (
        <div className="table-wrap">
          <table className="data">
            <thead>
              <tr>
                <th>{t('settings.holidays.name')}</th>
                <th>{t('leave.cols.dates')}</th>
                {canEdit && (
                  <th>
                    <span className="sr-only">{t('common.actions')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {holidays.map((h) => (
                <tr key={h.id} className={h.endsOn < todayIso() ? 'muted' : undefined}>
                  <td>{h.name}</td>
                  <td>
                    {h.startsOn === h.endsOn
                      ? formatDate(h.startsOn, lang, { withYear: true })
                      : `${formatDate(h.startsOn, lang, { withYear: true })} – ${formatDate(h.endsOn, lang, { withYear: true })}`}
                  </td>
                  {canEdit && (
                    <td className="act">
                      <button
                        type="button"
                        className="btn sm danger"
                        disabled={remove.isPending}
                        onClick={() => remove.mutate(h.id)}
                        aria-label={t('settings.holidays.deleteNamed', { name: h.name })}
                      >
                        {t('settings.holidays.delete')}
                      </button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
