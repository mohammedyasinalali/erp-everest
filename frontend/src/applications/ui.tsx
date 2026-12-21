import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { countryName } from './text'
import { fileUrl } from '../agents/api'
import Field from '../components/Field'
import { formatDate } from '../lib/format'
import { countryCodes } from './countries'
import type { ApplicationFile, ApplicationRow, ApplicationStage, ApplicationStep } from './types'

const tone: Record<ApplicationStage, string> = {
  Submitted: 'info',
  MissingPapers: 'warn',
  PreliminaryAcceptance: 'info',
  PaymentUnderReview: 'info',
  FinalAcceptance: 'ok',
  Completed: 'ok',
  Rejected: 'rejected',
  Cancelled: 'muted',
}

export function StagePill({ stage }: { stage: ApplicationStage }) {
  const { t } = useTranslation()
  return <span className={`pill ${tone[stage]}`}>{t(`applications.stages.${stage}`)}</span>
}

export function CountrySelect({
  value,
  onChange,
  label,
  required,
  error,
}: {
  value: string
  onChange: (code: string) => void
  label: string
  required?: boolean
  error?: string
}) {
  const { t, i18n } = useTranslation()
  const options = countryCodes
    .map((code) => ({ code, name: countryName(code, i18n.language) }))
    .sort((a, b) => a.name.localeCompare(b.name, i18n.language))
  return (
    <Field label={label} error={error}>
      {(a11y) => (
        <select {...a11y} value={value} required={required} onChange={(e) => onChange(e.target.value)}>
          <option value="">{t('applications.pickCountry')}</option>
          {options.map((o) => (
            <option key={o.code} value={o.code}>
              {o.name}
            </option>
          ))}
        </select>
      )}
    </Field>
  )
}

export function ApplicationsTable({
  rows,
  linkTo,
  showStudent = true,
}: {
  rows: ApplicationRow[]
  linkTo: (row: ApplicationRow) => string
  showStudent?: boolean
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('applications.cols.code')}</th>
            {showStudent && <th>{t('applications.cols.student')}</th>}
            <th>{t('applications.cols.program')}</th>
            <th className="hide-sm">{t('applications.cols.intake')}</th>
            <th>{t('applications.cols.stage')}</th>
            <th className="hide-sm">{t('applications.cols.since')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((a) => (
            <tr key={a.id}>
              <td>
                <Link to={linkTo(a)} dir="ltr" className="code">
                  <b>{a.code}</b>
                </Link>
              </td>
              {showStudent && (
                <td>
                  {a.student.name}
                  <small className="muted code" dir="ltr">
                    {a.studentCode}
                  </small>
                </td>
              )}
              <td>
                <b>{a.university.name}</b>
                <small className="sub">
                  {a.program.name} · {t(`programs.degrees.${a.degree}`)}
                </small>
              </td>
              <td className="hide-sm">{t('applications.intake', { term: t(`applications.terms.${a.intakeTerm}`), year: a.intakeYear })}</td>
              <td>
                <StagePill stage={a.stage} />
              </td>
              <td className="hide-sm">{formatDate(a.stageChangedAt, lang, { withYear: true })}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function waited(minutes: number, t: TFunction): string {
  if (minutes < 60) return t('applications.waited.minutes', { count: minutes })
  if (minutes < 60 * 48) return t('applications.waited.hours', { count: Math.round(minutes / 60) })
  return t('applications.waited.days', { count: Math.round(minutes / 1440) })
}

/** Every stage change: who, when (server time), how long the stage before it lasted, and the note. */
export function ApplicationHistory({ history, everest }: { history: ApplicationStep[]; everest: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <ol className="history">
      {[...history].reverse().map((h, i) => (
        <li key={`${h.at}-${i}`}>
          <div>
            <StagePill stage={h.to} />{' '}
            <small className="muted">
              {formatDate(h.at, lang, { withYear: true })} · {new Date(h.at).toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })}
              {' · '}
              {h.by ?? everest}
              {h.from && <> · {t('applications.waitedIn', { stage: t(`applications.stages.${h.from}`), time: waited(h.waitedMinutes, t) })}</>}
            </small>
          </div>
          {h.note && <p className="note">{h.note}</p>}
        </li>
      ))}
    </ol>
  )
}

export function ApplicationFiles({ files }: { files: ApplicationFile[] }) {
  const { t, i18n } = useTranslation()
  if (files.length === 0) return <p className="empty">{t('applications.noFiles')}</p>
  return (
    <ul className="file-list">
      {files.map((f) => (
        <li key={f.id}>
          <a href={fileUrl(f.file.id)} target="_blank" rel="noreferrer">
            {t(`applications.fileKinds.${f.kind}`)}
          </a>{' '}
          <small className="muted">
            {formatDate(f.uploadedAt, i18n.language, { withYear: true })}
            {f.byAgent && ` · ${t('applications.byAgent')}`}
          </small>
        </li>
      ))}
    </ul>
  )
}
