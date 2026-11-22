import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { currencies, parseAmount, type Currency } from '../../lib/format'
import { useSaveProgram } from '../../programs/api'
import { degrees, programStatuses, studyLanguages, type Degree, type ProgramRow, type ProgramStatus, type StudyLanguage } from '../../programs/types'
import { useUniversities } from '../../students/api'

type Form = {
  universityId: string
  name: string
  faculty: string
  degree: Degree
  language: StudyLanguage
  languageNote: string
  currency: Currency
  annualFee: string
  advancePayment: string
  prepSchool: string
  deposit: string
  feesNote: string
  thesis: 'yes' | 'no'
  distance: boolean
  evening: boolean
  status: ProgramStatus
  durationYears: string
  academicYear: string
  notes: string
}

const text = (n: number | null) => (n === null || n === undefined ? '' : String(n))

function toForm(p?: ProgramRow): Form {
  return {
    universityId: p?.universityId ?? '',
    name: p?.name ?? '',
    faculty: p?.faculty ?? '',
    degree: p?.degree ?? 'Bachelor',
    language: p?.language ?? 'English',
    languageNote: p?.languageNote ?? '',
    currency: p?.currency ?? 'USD',
    annualFee: text(p?.annualFee ?? null),
    advancePayment: text(p?.advancePayment ?? null),
    prepSchool: text(p?.prepSchool ?? null),
    deposit: text(p?.deposit ?? null),
    feesNote: p?.feesNote ?? '',
    thesis: p?.thesis === false ? 'no' : 'yes',
    distance: p?.distance ?? false,
    evening: p?.evening ?? false,
    status: p?.status ?? 'Available',
    durationYears: text(p?.durationYears ?? null),
    academicYear: p?.academicYear ?? '',
    notes: p?.notes ?? '',
  }
}

/** Add a program to the catalog, or edit one when `program` is given. */
export default function ProgramFormDialog({ open, program, onClose }: { open: boolean; program?: ProgramRow; onClose: () => void }) {
  const { t } = useTranslation()
  const universities = useUniversities()
  const save = useSaveProgram(program?.id)
  const [form, setForm] = useState(() => toForm(program))
  const [wasOpen, setWasOpen] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm(toForm(program))
      setError(null)
    }
  }

  const set = <K extends keyof Form>(key: K) => (value: Form[K]) => setForm((f) => ({ ...f, [key]: value }))
  const orNull = (v: string) => (v.trim() ? v.trim() : null)
  const amount = (v: string) => (v.trim() ? parseAmount(v) : null)

  function submit() {
    if (!form.universityId) return setError(t('students.enrollment.chooseUniversity'))
    const annual = parseAmount(form.annualFee)
    if (!annual) return setError(t('programs.form.feeRequired'))
    const optional = [form.advancePayment, form.prepSchool, form.deposit].map(amount)
    if ([form.advancePayment, form.prepSchool, form.deposit].some((v, i) => v.trim() && optional[i] === null))
      return setError(t('programs.form.feeInvalid'))
    if (optional[0] !== null && optional[0] > annual) return setError(t('programs.form.advanceTooHigh'))
    const duration = form.durationYears.trim() ? Number(form.durationYears) : null
    if (duration !== null && !(duration > 0 && duration <= 10)) return setError(t('programs.form.durationInvalid'))

    setError(null)
    save.mutate(
      {
        universityId: form.universityId,
        name: form.name.trim(),
        faculty: orNull(form.faculty),
        degree: form.degree,
        language: form.language,
        languageNote: orNull(form.languageNote),
        currency: form.currency,
        annualFee: annual,
        advancePayment: optional[0],
        prepSchool: optional[1],
        deposit: optional[2],
        feesNote: orNull(form.feesNote),
        thesis: form.degree === 'Master' ? form.thesis === 'yes' : null,
        distance: form.distance,
        evening: form.evening,
        status: form.status,
        durationYears: duration,
        academicYear: orNull(form.academicYear),
        notes: orNull(form.notes),
      },
      {
        onSuccess: onClose,
        onError: (err) =>
          setError(
            err instanceof ApiError && err.code === 'duplicate_program'
              ? t('programs.form.duplicate')
              : err instanceof ApiError && err.status === 400
                ? t('students.form.invalid')
                : t('common.saveError'),
          ),
      },
    )
  }

  const money = (key: 'annualFee' | 'advancePayment' | 'prepSchool' | 'deposit', label: string) => (
    <label className="field">
      <span>{label}</span>
      <input dir="ltr" type="number" inputMode="decimal" min="0" step="0.01" value={form[key]} onChange={(e) => set(key)(e.target.value)} />
    </label>
  )

  return (
    <Dialog
      open={open}
      title={program ? t('programs.form.editTitle') : t('programs.form.addTitle')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('programs.filter.university')}</span>
        <select required value={form.universityId} onChange={(e) => set('universityId')(e.target.value)}>
          <option value="" disabled>
            {t('students.enrollment.chooseUniversity')}
          </option>
          {(universities.data ?? []).map((u) => (
            <option key={u.id} value={u.id}>
              {u.name}
            </option>
          ))}
        </select>
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('programs.filter.major')}</span>
          <input required dir="auto" maxLength={200} value={form.name} onChange={(e) => set('name')(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('programs.faculty')}</span>
          <input dir="auto" maxLength={200} value={form.faculty} onChange={(e) => set('faculty')(e.target.value)} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('programs.filter.degree')}</span>
          <select value={form.degree} onChange={(e) => set('degree')(e.target.value as Degree)}>
            {degrees.map((d) => (
              <option key={d} value={d}>
                {t(`programs.degrees.${d}`)}
              </option>
            ))}
          </select>
        </label>
        {form.degree === 'Master' && (
          <label className="field">
            <span>{t('programs.filter.thesis')}</span>
            <select value={form.thesis} onChange={(e) => set('thesis')(e.target.value as 'yes' | 'no')}>
              <option value="yes">{t('programs.filter.withThesis')}</option>
              <option value="no">{t('programs.filter.withoutThesis')}</option>
            </select>
          </label>
        )}
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('programs.filter.language')}</span>
          <select value={form.language} onChange={(e) => set('language')(e.target.value as StudyLanguage)}>
            {studyLanguages.map((l) => (
              <option key={l} value={l}>
                {t(`programs.languages.${l}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('programs.form.languageNote')}</span>
          <input dir="ltr" maxLength={40} placeholder="70%TR-30%EN" value={form.languageNote} onChange={(e) => set('languageNote')(e.target.value)} />
        </label>
      </div>

      <h3 className="form-section">{t('programs.form.feesSection')}</h3>
      <div className="field-row">
        <label className="field">
          <span>{t('upload.currency')}</span>
          <select value={form.currency} onChange={(e) => set('currency')(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
        {money('annualFee', t('programs.form.annualFee'))}
      </div>
      <div className="field-row">
        {money('advancePayment', t('programs.fees.advance'))}
        {money('prepSchool', t('programs.fees.prep'))}
      </div>
      <div className="field-row">
        {money('deposit', t('programs.fees.deposit'))}
        <label className="field">
          <span>{t('programs.form.feesNote')}</span>
          <input maxLength={300} value={form.feesNote} onChange={(e) => set('feesNote')(e.target.value)} />
        </label>
      </div>

      <h3 className="form-section">{t('programs.form.detailsSection')}</h3>
      <div className="field-row">
        <label className="field">
          <span>{t('programs.filter.status')}</span>
          <select value={form.status} onChange={(e) => set('status')(e.target.value as ProgramStatus)}>
            {programStatuses.map((s) => (
              <option key={s} value={s}>
                {t(`programs.status.${s}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('programs.form.duration')}</span>
          <input dir="ltr" type="number" min="0.5" max="10" step="0.5" value={form.durationYears} onChange={(e) => set('durationYears')(e.target.value)} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('programs.form.academicYear')}</span>
          <input dir="ltr" maxLength={20} placeholder="2026-2027" value={form.academicYear} onChange={(e) => set('academicYear')(e.target.value)} />
        </label>
        <div className="field checks">
          <label>
            <input type="checkbox" checked={form.distance} onChange={(e) => set('distance')(e.target.checked)} /> {t('programs.distance')}
          </label>
          <label>
            <input type="checkbox" checked={form.evening} onChange={(e) => set('evening')(e.target.checked)} /> {t('programs.evening')}
          </label>
        </div>
      </div>
      <label className="field">
        <span>{t('programs.form.notes')}</span>
        <textarea maxLength={2000} value={form.notes} onChange={(e) => set('notes')(e.target.value)} />
      </label>
    </Dialog>
  )
}
