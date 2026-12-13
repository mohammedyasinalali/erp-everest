import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { countryName } from './text'
import { fileUrl } from '../agents/api'
import Dialog from '../components/Dialog'
import FileDrop from '../components/FileDrop'
import { ApiError } from '../lib/api'
import { isAcceptedFile, MAX_FILE_BYTES } from '../lib/files'
import { formatDate, formatMoney, parseAmount } from '../lib/format'
import { useCreateApplication, useProgramSearch, useUploadStudentFile } from './api'
import { countryCodes } from './countries'
import {
  intakeTerms,
  studentFileKinds,
  type ApplicationDetail,
  type ApplicationFile,
  type ApplicationRow,
  type ApplicationStage,
  type ApplicationStep,
  type IntakeTerm,
  type StudentFile,
  type StudentFileKind,
} from './types'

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
}: {
  value: string
  onChange: (code: string) => void
  label: string
  required?: boolean
}) {
  const { t, i18n } = useTranslation()
  const options = countryCodes
    .map((code) => ({ code, name: countryName(code, i18n.language) }))
    .sort((a, b) => a.name.localeCompare(b.name, i18n.language))
  return (
    <label className="field">
      <span>{label}</span>
      <select value={value} required={required} onChange={(e) => onChange(e.target.value)}>
        <option value="">{t('applications.pickCountry')}</option>
        {options.map((o) => (
          <option key={o.code} value={o.code}>
            {o.name}
          </option>
        ))}
      </select>
    </label>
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

/** The student's papers, with an upload button. `base` is `/students/{id}` or `/portal/students/{id}`. */
export function StudentFilesCard({ files, base }: { files: StudentFile[]; base: string }) {
  const { t, i18n } = useTranslation()
  const upload = useUploadStudentFile(base)
  const [open, setOpen] = useState(false)
  const [kind, setKind] = useState<StudentFileKind>('Passport')
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)

  function start() {
    const missing = studentFileKinds.find((k) => k !== 'Other' && !files.some((f) => f.kind === k))
    setKind(missing ?? 'Other')
    setFile(null)
    setError(null)
    setOpen(true)
  }

  function submit() {
    if (!file) return setError(t('upload.errors.noFile'))
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file)) return setError(t('upload.errors.type'))
    upload.mutate(
      { kind, file },
      {
        onSuccess: () => setOpen(false),
        onError: (err) => setError(err instanceof ApiError && err.status === 400 ? t('upload.errors.invalid') : t('upload.errors.network')),
      },
    )
  }

  return (
    <section className="card" aria-labelledby="student-files">
      <div className="pane-head">
        <h2 id="student-files">{t('applications.papers')}</h2>
        <button type="button" className="btn sm" onClick={start}>
          {t('applications.uploadPaper')}
        </button>
      </div>
      {files.length === 0 ? (
        <p className="empty">{t('applications.noPapers')}</p>
      ) : (
        <ul className="file-list">
          {files.map((f) => (
            <li key={f.id}>
              <a href={fileUrl(f.file.id)} target="_blank" rel="noreferrer">
                {t(`applications.paperKinds.${f.kind}`)}
              </a>{' '}
              <small className="muted">
                {formatDate(f.uploadedAt, i18n.language, { withYear: true })}
                {f.byAgent && ` · ${t('applications.byAgent')}`}
              </small>
            </li>
          ))}
        </ul>
      )}
      <Dialog
        open={open}
        title={t('applications.uploadPaper')}
        submitLabel={t('documents.upload')}
        submitting={upload.isPending}
        onSubmit={submit}
        onClose={() => setOpen(false)}
      >
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <label className="field">
          <span>{t('applications.paperKind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as StudentFileKind)}>
            {studentFileKinds.map((k) => (
              <option key={k} value={k}>
                {t(`applications.paperKinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
        <FileDrop file={file} onChange={setFile} />
      </Dialog>
    </section>
  )
}

const thisYear = new Date().getFullYear()

/**
 * Apply to a program (R01-02): the program brings university, degree, faculty and language; the semester is
 * picked here; the fee is the catalog's, which staff may change.
 */
export function NewApplicationDialog({
  open,
  base,
  allowFee,
  onClose,
  onCreated,
}: {
  open: boolean
  base: string
  allowFee: boolean
  onClose: () => void
  onCreated: (detail: ApplicationDetail) => void
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const create = useCreateApplication(base)
  const [search, setSearch] = useState('')
  const [programId, setProgramId] = useState('')
  const [year, setYear] = useState(thisYear + 1)
  const [term, setTerm] = useState<IntakeTerm>('Fall')
  const [fee, setFee] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  const programs = useProgramSearch(search, open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setSearch('')
      setProgramId('')
      setYear(thisYear + 1)
      setTerm('Fall')
      setFee('')
      setError(null)
    }
  }

  const items = programs.data?.items ?? []
  const picked = items.find((p) => p.id === programId)

  function submit() {
    if (!programId) return setError(t('applications.new.pickProgram'))
    const amount = allowFee && fee.trim() ? parseAmount(fee) : null
    if (allowFee && fee.trim() && (amount === null || amount <= 0)) return setError(t('applications.new.badFee'))
    create.mutate(
      { programId, intakeYear: year, intakeTerm: term, fee: amount },
      {
        onSuccess: onCreated,
        onError: (err) =>
          setError(
            err instanceof ApiError && err.code === 'open_application_exists'
              ? t('applications.errors.openExists')
              : err instanceof ApiError && err.status === 400
                ? t('applications.errors.invalid')
                : t('common.saveError'),
          ),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('applications.new.title')}
      subtitle={t('applications.new.subtitle')}
      submitLabel={t('applications.new.submit')}
      submitting={create.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('applications.new.search')}</span>
        <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t('applications.new.searchHint')} />
      </label>
      <fieldset className="program-pick">
        <legend className="sr-only">{t('applications.cols.program')}</legend>
        {items.length === 0 ? (
          <p className="empty">{programs.isLoading ? t('common.loading') : t('applications.new.noPrograms')}</p>
        ) : (
          items.slice(0, 12).map((p) => (
            <label key={p.id} className="radio-row">
              <input type="radio" name="program" value={p.id} checked={programId === p.id} onChange={() => setProgramId(p.id)} />
              <span>
                <b>{p.university}</b> · {p.name}
                <small className="muted">
                  {' '}
                  {[t(`programs.degrees.${p.degree}`), t(`programs.languages.${p.language}`), p.faculty].filter(Boolean).join(' · ')}
                  {' · '}
                  <span dir="ltr">{formatMoney({ amount: p.advancePayment ?? p.annualFee, currency: p.currency }, lang)}</span>
                </small>
              </span>
            </label>
          ))
        )}
      </fieldset>
      <div className="field-row">
        <label className="field">
          <span>{t('applications.new.term')}</span>
          <select value={term} onChange={(e) => setTerm(e.target.value as IntakeTerm)}>
            {intakeTerms.map((x) => (
              <option key={x} value={x}>
                {t(`applications.terms.${x}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('applications.new.year')}</span>
          <select value={year} onChange={(e) => setYear(Number(e.target.value))}>
            {[thisYear, thisYear + 1, thisYear + 2].map((y) => (
              <option key={y} value={y}>
                {y}
              </option>
            ))}
          </select>
        </label>
      </div>
      {allowFee && (
        <label className="field">
          <span>{t('applications.new.fee')}</span>
          <input
            inputMode="decimal"
            dir="ltr"
            value={fee}
            onChange={(e) => setFee(e.target.value)}
            placeholder={picked ? String(picked.advancePayment ?? picked.annualFee) : ''}
          />
          <small className="muted">{t('applications.new.feeHint')}</small>
        </label>
      )}
    </Dialog>
  )
}
