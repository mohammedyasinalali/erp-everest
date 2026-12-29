import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { useAuth } from '../auth/context'
import { can } from '../auth/types'
import { useAddHoliday, useCalendar, useDeleteHoliday, useSetWeekend, weekDays, type DayOfWeek } from '../calendar/api'
import Dialog from '../components/Dialog'
import Form, { type FormProblem } from '../components/Form'
import LogoField from '../components/LogoField'
import { saveLogo, type LogoChange } from '../lib/logos'
import { COMPANY_LOGO_PATH, companyLogoKey, useCompanyLogo } from '../lib/companyLogo'
import QueryState from '../components/QueryState'
import { api, ApiError } from '../lib/api'
import { formatDate, todayIso } from '../lib/format'
import { refused } from '../lib/refusal'
import { useSaveUniversity, useUniversities } from '../students/api'
import type { University } from '../students/types'
import BackupsCard from './BackupsCard'
import MarketsCard from './MarketsCard'

/**
 * Company settings: the work calendar (weekly days off and public holidays), universities and, for management, the
 * markets, the company's logo and the backups; and the user's own sign-in.
 */
export default function SettingsPage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const calendar = useCalendar()

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('nav.settings')}</h1>
          <p>{t('settings.subtitle')}</p>
        </div>
      </div>
      <SecurityCard />
      <QueryState query={calendar}>
        {(c) => (
          <>
            <WeekendCard weekend={c.weekendDays} canEdit={c.canEdit} />
            <HolidaysCard holidays={c.holidays} canEdit={c.canEdit} />
          </>
        )}
      </QueryState>
      <UniversitiesCard />
      {state.user?.role === 'Admin' && <MarketsCard />}
      {state.user?.role === 'Admin' && <CompanyLogoCard />}
      {state.user?.role === 'Admin' && <BackupsCard />}
    </>
  )
}

/** Management uploads the logo once; it then shows on the sign-in page, the menu, the browser tab and the PDFs. */
function CompanyLogoCard() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const current = useCompanyLogo()
  const [change, setChange] = useState<LogoChange>({ kind: 'keep' })
  const [saving, setSaving] = useState(false)
  const [result, setResult] = useState<'saved' | 'error' | null>(null)

  async function save() {
    setSaving(true)
    setResult(null)
    try {
      await saveLogo(COMPANY_LOGO_PATH, change)
      setChange({ kind: 'keep' })
      await queryClient.invalidateQueries({ queryKey: companyLogoKey })
      setResult('saved')
    } catch {
      setResult('error')
    } finally {
      setSaving(false)
    }
  }

  return (
    <section className="card" aria-labelledby="settings-company-logo">
      <h2 id="settings-company-logo">{t('settings.companyLogo.title')}</h2>
      <p className="muted" style={{ marginTop: 0 }}>
        {t('settings.companyLogo.subtitle')}
      </p>
      <LogoField
        currentUrl={current}
        change={change}
        onChange={(next) => {
          setResult(null)
          setChange(next)
        }}
      />
      {result === 'error' && (
        <p className="notice" role="alert">
          {t('common.saveError')}
        </p>
      )}
      <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
        <button type="button" className="btn primary" disabled={change.kind === 'keep' || saving} onClick={() => void save()}>
          {t('common.save')}
        </button>
        {result === 'saved' && (
          <span className="muted" role="status">
            {t('settings.companyLogo.saved')}
          </span>
        )}
      </div>
    </section>
  )
}

function WeekendCard({ weekend, canEdit }: { weekend: DayOfWeek[]; canEdit: boolean }) {
  const { t, i18n } = useTranslation()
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
      {canEdit ? (
        <div className="filters" role="group" aria-label={t('settings.weekend.title')} style={{ marginBottom: 16 }}>
          {weekDays.map((day) => (
            <button key={day} type="button" aria-pressed={days.includes(day)} onClick={() => toggle(day)}>
              {t(`settings.days.${day}`)}
            </button>
          ))}
        </div>
      ) : (
        // Only the CEO and HR change it; everyone else just sees which days are off.
        <p style={{ margin: 0 }}>{new Intl.ListFormat(i18n.language).format(weekDays.filter((d) => days.includes(d)).map((d) => t(`settings.days.${d}`)))}</p>
      )}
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
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    setProblem(null)
    add.mutate(
      { name: name.trim(), startsOn: from, endsOn: to },
      {
        onSuccess: () => setName(''),
        onError: (err) => setProblem(refused(err, t, { endsOn: t('settings.holidays.badEnd') })),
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
        <Form onSubmit={submit} problem={problem} style={{ marginBottom: 18 }}>
          <div className="holiday-form">
            <label className="field">
              <span>{t('settings.holidays.name')}</span>
              <input
                name="name"
                required
                maxLength={120}
                value={name}
                placeholder={t('settings.holidays.namePlaceholder')}
                onChange={(e) => setName(e.target.value)}
              />
            </label>
            <label className="field">
              <span>{t('leave.from')}</span>
              <input
                name="startsOn"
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
              <input name="endsOn" type="date" required min={from} value={to} onChange={(e) => setTo(e.target.value)} />
            </label>
            <button type="submit" className="btn primary" disabled={add.isPending}>
              + {t('settings.holidays.add')}
            </button>
          </div>
        </Form>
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

/** Universities students are enrolled at. Those who keep the fees catalog add and change them. */
function UniversitiesCard() {
  const { t } = useTranslation()
  const mayKeep = can(useAuth().state.user, 'programs.manage')
  const universities = useUniversities()
  const [editing, setEditing] = useState<University | 'new' | null>(null)

  return (
    <section className="card">
      <div className="pane-head" style={{ justifyContent: 'space-between' }}>
        <div>
          <h2 style={{ margin: 0 }}>{t('settings.universities.title')}</h2>
          <p className="muted" style={{ margin: '4px 0 0' }}>
            {t('settings.universities.subtitle')}
          </p>
        </div>
        {mayKeep && (
          <button type="button" className="btn primary" onClick={() => setEditing('new')}>
            + {t('settings.universities.add')}
          </button>
        )}
      </div>
      <QueryState query={universities}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="empty">{t('settings.universities.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="data">
                <thead>
                  <tr>
                    <th>{t('settings.universities.name')}</th>
                    <th>{t('settings.universities.place')}</th>
                    <th>{t('settings.universities.students')}</th>
                    {mayKeep && (
                      <th>
                        <span className="sr-only">{t('common.actions')}</span>
                      </th>
                    )}
                  </tr>
                </thead>
                <tbody>
                  {rows.map((u) => (
                    <tr key={u.id}>
                      <td dir="auto">{u.name}</td>
                      <td>{[u.city, u.country].filter(Boolean).join('، ')}</td>
                      <td>{u.students}</td>
                      {mayKeep && (
                        <td className="act">
                          <button
                            type="button"
                            className="btn sm"
                            aria-label={t('settings.universities.editNamed', { name: u.name })}
                            onClick={() => setEditing(u)}
                          >
                            {t('common.edit')}
                          </button>
                        </td>
                      )}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )
        }
      </QueryState>
      {mayKeep && <UniversityDialog university={editing} onClose={() => setEditing(null)} />}
    </section>
  )
}

function UniversityDialog({ university, onClose }: { university: University | 'new' | null; onClose: () => void }) {
  const { t } = useTranslation()
  const existing = university && university !== 'new' ? university : undefined
  /** A new university that was saved, though its logo wasn't: saving again corrects it instead of adding it twice. */
  const [savedId, setSavedId] = useState<string>()
  const save = useSaveUniversity(existing?.id ?? savedId)
  const [name, setName] = useState('')
  const [country, setCountry] = useState('')
  const [city, setCity] = useState('')
  const [protection, setProtection] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState<University | 'new' | null>(null)
  const [logo, setLogo] = useState<LogoChange>({ kind: 'keep' })
  const [savingLogo, setSavingLogo] = useState(false)
  const client = useQueryClient()

  if (university !== shown) {
    setShown(university)
    if (university) {
      setSavedId(undefined)
      setName(existing?.name ?? '')
      setCountry(existing?.country ?? '')
      setCity(existing?.city ?? '')
      setProtection(existing?.protectionDays ? String(existing.protectionDays) : '')
      setProblem(null)
      setLogo({ kind: 'keep' })
    }
  }

  function submit() {
    setProblem(null)
    save.mutate(
      { name: name.trim(), country: country.trim(), city: city.trim() || null, protectionDays: protection ? Number(protection) : null },
      {
        onSuccess: async (saved) => {
          setSavedId(saved.id)
          setSavingLogo(true)
          try {
            await saveLogo(`/universities/${saved.id}/logo`, logo)
            if (logo.kind !== 'keep') await client.invalidateQueries({ queryKey: ['universities'] })
            onClose()
          } catch {
            setProblem({ fields: { logo: t('logo.saveError') } })
          } finally {
            setSavingLogo(false)
          }
        },
        onError: (err) =>
          setProblem(
            err instanceof ApiError && err.code === 'duplicate_name' ? { fields: { name: t('settings.universities.duplicate') } } : refused(err, t),
          ),
      },
    )
  }

  return (
    <Dialog
      open={university !== null}
      title={existing ? t('settings.universities.editTitle') : t('settings.universities.add')}
      submitLabel={t('common.save')}
      submitting={save.isPending || savingLogo}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('settings.universities.name')}</span>
        <input name="name" required dir="auto" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('settings.universities.country')}</span>
          <input name="country" required maxLength={100} value={country} onChange={(e) => setCountry(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('settings.universities.city')}</span>
          <input name="city" maxLength={100} value={city} onChange={(e) => setCity(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('settings.universities.protection')}</span>
        <input
          name="protectionDays"
          type="number"
          min={1}
          max={3650}
          step={1}
          inputMode="numeric"
          value={protection}
          onChange={(e) => setProtection(e.target.value)}
        />
        <small className="muted">{t('settings.universities.protectionHint')}</small>
      </label>
      <LogoField currentUrl={existing?.hasLogo ? `/api/universities/${existing.id}/logo` : null} change={logo} onChange={setLogo} />
    </Dialog>
  )
}

interface TwoFactorStatus {
  enabled: boolean
  required: boolean
  recoveryCodesLeft: number
}

/** The user's own two-step sign-in: turn it on, get new recovery codes, or turn it off (unless required). */
function SecurityCard() {
  const { t } = useTranslation()
  const { twoFactorChanged } = useAuth()
  const client = useQueryClient()
  const status = useQuery({
    queryKey: ['two-factor'],
    queryFn: ({ signal }) => api.get<TwoFactorStatus>('/auth/two-factor', { signal }),
  })
  const [asking, setAsking] = useState<'codes' | 'disable' | null>(null)
  const [code, setCode] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [busy, setBusy] = useState(false)
  const [codes, setCodes] = useState<string[] | null>(null)

  async function submit() {
    setBusy(true)
    setProblem(null)
    try {
      if (asking === 'codes') {
        setCodes((await api.post<{ codes: string[] }>('/auth/two-factor/recovery-codes', { code: code.trim() })).codes)
      } else {
        await api.post('/auth/two-factor/disable', { code: code.trim() })
        twoFactorChanged(false)
      }
      setAsking(null)
      void client.invalidateQueries({ queryKey: ['two-factor'] })
    } catch (err) {
      setProblem(refused(err, t, { code: t('twoFactor.errors.invalid_code') }))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="card">
      <h2>{t('twoFactor.settingsTitle')}</h2>
      <QueryState query={status}>
        {(s) => (
          <>
            <p className="muted" style={{ marginTop: 0 }}>
              {s.enabled ? t('twoFactor.isOn', { count: s.recoveryCodesLeft }) : t('twoFactor.isOff')}
              {s.required && ` ${t('twoFactor.requiredForPosition')}`}
            </p>
            {codes && (
              <ul dir="ltr" aria-label={t('twoFactor.codesTitle')} style={{ columns: 2, fontFamily: 'ui-monospace, monospace', listStyle: 'none', padding: 0 }}>
                {codes.map((c) => (
                  <li key={c}>{c}</li>
                ))}
              </ul>
            )}
            <div className="actions" style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }}>
              {!s.enabled ? (
                <Link className="btn primary" to="/two-factor">
                  {t('twoFactor.turnOn')}
                </Link>
              ) : (
                <>
                  <button type="button" className="btn" onClick={() => { setCode(''); setProblem(null); setAsking('codes') }}>
                    {t('twoFactor.newCodes')}
                  </button>
                  {!s.required && (
                    <button type="button" className="btn danger" onClick={() => { setCode(''); setProblem(null); setAsking('disable') }}>
                      {t('twoFactor.turnOff')}
                    </button>
                  )}
                </>
              )}
            </div>
          </>
        )}
      </QueryState>
      <Dialog
        open={asking !== null}
        title={asking === 'disable' ? t('twoFactor.turnOff') : t('twoFactor.newCodes')}
        subtitle={t('twoFactor.confirmWithCode')}
        submitLabel={asking === 'disable' ? t('twoFactor.turnOff') : t('twoFactor.newCodes')}
        submitting={busy}
        danger={asking === 'disable'}
        problem={problem}
        onClose={() => setAsking(null)}
        onSubmit={() => void submit()}
      >
        <label className="field">
          <span>{t('twoFactor.code')}</span>
          <input
            name="code"
            dir="ltr"
            required
            autoComplete="one-time-code"
            inputMode="numeric"
            maxLength={8}
            value={code}
            onChange={(e) => setCode(e.target.value)}
          />
        </label>
      </Dialog>
    </section>
  )
}
