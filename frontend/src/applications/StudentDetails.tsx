import { useEffect, useId, useRef, useState, type FormEvent, type RefObject } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../agents/api'
import Dialog from '../components/Dialog'
import Field from '../components/Field'
import { degrees } from '../programs/types'
import { useSaveStudent } from '../students/api'
import { useSavePortalStudent } from './api'
import { checkStudent, studentBody, studentForm, studentSaveError, type FieldErrors, type StudentForm, type StudentFormError } from './studentForm'
import type { RegisteredStudent } from './types'
import { CountrySelect } from './ui'

/** A student's details: their state, checks and saving, for staff and (with `portal`) for agents. */
function useStudentDetails(
  portal: boolean,
  student: RegisteredStudent | undefined,
  needs: { degree: boolean; passport: boolean },
  onSaved: (id: string) => void,
) {
  const { t } = useTranslation()
  const staffSave = useSaveStudent(student?.id)
  const portalSave = useSavePortalStudent(student?.id)
  const [form, setForm] = useState(() => studentForm(student))
  const [error, setError] = useState<StudentFormError | null>(null)
  const fields = useRef<HTMLDivElement>(null)

  // Refused: go to the first wrong field. Only then, not while it is being corrected.
  const [refusals, setRefusals] = useState(0)
  useEffect(() => {
    if (refusals > 0) fields.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
  }, [refusals])

  function refuse(next: StudentFormError) {
    setError(next)
    setRefusals((n) => n + 1)
  }

  function change(values: Partial<StudentForm>) {
    setForm((f) => ({ ...f, ...values }))
    setError((e) => {
      const left = Object.entries(e?.fields ?? {}).filter(([key]) => !(key in values))
      return left.length > 0 ? { ...e, fields: Object.fromEntries(left) } : null
    })
  }

  function submit() {
    const wrong = checkStudent(form, needs, t)
    // A date typed halfway reads as empty: say so instead of saving without it.
    if (fields.current?.querySelector<HTMLInputElement>('input[type="date"]')?.validity.badInput) {
      wrong.birthDate = t('students.form.errors.birthDate')
    }
    if (Object.keys(wrong).length > 0) return refuse({ fields: wrong })
    setError(null)
    const { agentId, ...body } = studentBody(form)
    const done = {
      onSuccess: (saved: { id: string }) => onSaved(saved.id),
      onError: (err: unknown) => refuse(studentSaveError(err, t)),
    }
    if (portal) portalSave.mutate(body, done)
    else staffSave.mutate({ ...body, agentId }, done)
  }

  function reset() {
    setForm(studentForm(student))
    setError(null)
  }

  return { form, change, fields, error, submit, reset, saving: staffSave.isPending || portalSave.isPending }
}

/** The names the fields carry on screen, in their order there. */
const labels: Record<keyof StudentForm, string> = {
  degree: 'students.form.degree',
  fullName: 'students.form.fullName',
  passportNumber: 'students.form.passport',
  passportCountry: 'applications.passportCountry',
  nationality: 'students.form.nationality',
  birthDate: 'applications.birthDate',
  phone: 'students.form.phone',
  email: 'students.form.email',
  fatherName: 'students.form.fatherName',
  motherName: 'students.form.motherName',
  gender: 'students.form.gender',
  agentId: 'students.form.agent',
}

function FormError({ error }: { error: StudentFormError }) {
  const { t, i18n } = useTranslation()
  const wrong = (Object.keys(labels) as (keyof StudentForm)[]).filter((key) => error.fields[key]).map((key) => t(labels[key]))
  return (
    <>
      {error.text ?? t('students.form.errors.summary', { fields: wrong.join(i18n.language === 'ar' ? '، ' : ', ') })}{' '}
      {error.studentId && <Link to={`/students/${error.studentId}`}>{t('applications.duplicate.open')}</Link>}
    </>
  )
}

function StudentFields({
  portal,
  student,
  form,
  change,
  fields,
  errors = {},
  complete,
}: {
  portal: boolean
  student?: RegisteredStudent
  form: StudentForm
  change: (values: Partial<StudentForm>) => void
  fields: RefObject<HTMLDivElement | null>
  errors?: FieldErrors
  /** Registering: the passport and the degree are needed to go on. */
  complete: boolean
}) {
  const { t } = useTranslation()
  const agents = useAgents('All', '', { enabled: !portal })
  const hintId = useId()
  const set = (key: keyof StudentForm) => (e: { target: { value: string } }) => change({ [key]: e.target.value })
  // A passport already on file is changed by admissions after checking it (R01-01).
  const locked = !!student?.passportNumber && !student.canChangePassport
  const agentChanged = student && (student.agent?.id ?? '') !== form.agentId

  return (
    <div ref={fields}>
      <fieldset className="field choice">
        <legend>{t('students.form.degree')}</legend>
        <div className="choices">
          {degrees.map((d) => (
            <label key={d}>
              <input
                type="radio"
                name="degree"
                value={d}
                required={complete}
                checked={form.degree === d}
                onChange={set('degree')}
                aria-invalid={errors.degree ? true : undefined}
              />
              <span>{t(`programs.degrees.${d}`)}</span>
            </label>
          ))}
        </div>
        {errors.degree && <small className="field-error">{errors.degree}</small>}
      </fieldset>
      <Field label={t('students.form.fullName')} error={errors.fullName}>
        {(a11y) => (
          <input {...a11y} required maxLength={200} value={form.fullName} onChange={set('fullName')} placeholder={t('students.form.asInPassport')} />
        )}
      </Field>
      <div className="field-row">
        <Field label={t('students.form.passport')} error={errors.passportNumber}>
          {(a11y) => (
            <input
              {...a11y}
              dir="ltr"
              required={complete || portal}
              maxLength={50}
              value={form.passportNumber}
              onChange={set('passportNumber')}
              readOnly={locked}
            />
          )}
        </Field>
        {locked ? (
          <label className="field">
            <span>{t('applications.passportCountry')}</span>
            <input readOnly value={form.passportCountry} />
          </label>
        ) : (
          <CountrySelect
            required={complete || portal}
            label={t('applications.passportCountry')}
            value={form.passportCountry}
            onChange={(code) => change({ passportCountry: code })}
            error={errors.passportCountry}
          />
        )}
      </div>
      {locked && <small className="muted">{t(portal ? 'applications.passportLockedAgent' : 'applications.passportLockedHint')}</small>}
      <div className="field-row">
        <Field label={t('students.form.nationality')} error={errors.nationality}>
          {(a11y) => (
            <input {...a11y} maxLength={100} value={form.nationality} onChange={set('nationality')} />
          )}
        </Field>
        <Field label={t('applications.birthDate')} error={errors.birthDate}>
          {(a11y) => (
            <input {...a11y} type="date" value={form.birthDate} onChange={set('birthDate')} />
          )}
        </Field>
      </div>
      <div className="field-row">
        <Field label={t('students.form.phone')} error={errors.phone}>
          {(a11y) => (
            <input {...a11y} dir="ltr" type="tel" maxLength={40} value={form.phone} onChange={set('phone')} />
          )}
        </Field>
        <Field label={t('students.form.email')} error={errors.email}>
          {(a11y) => (
            <input {...a11y} dir="ltr" type="email" maxLength={254} value={form.email} onChange={set('email')} />
          )}
        </Field>
      </div>
      <div className="field-row">
        <Field label={t('students.form.fatherName')} error={errors.fatherName}>
          {(a11y) => (
            <input {...a11y} maxLength={200} value={form.fatherName} onChange={set('fatherName')} />
          )}
        </Field>
        <Field label={t('students.form.motherName')} error={errors.motherName}>
          {(a11y) => (
            <input {...a11y} maxLength={200} value={form.motherName} onChange={set('motherName')} />
          )}
        </Field>
      </div>
      <div className="field-row">
        <Field label={t('students.form.gender')} error={errors.gender}>
          {(a11y) => (
            <select {...a11y} value={form.gender} onChange={set('gender')}>
              <option value="">—</option>
              <option value="Male">{t('students.form.genders.Male')}</option>
              <option value="Female">{t('students.form.genders.Female')}</option>
            </select>
          )}
        </Field>
        {!portal && (
          <Field label={t('students.form.agent')} error={errors.agentId}>
            {(a11y) => (
              <select {...a11y} value={form.agentId} onChange={set('agentId')} aria-describedby={a11y['aria-describedby'] ?? hintId}>
                <option value="">{t('students.form.noAgent')}</option>
                {(agents.data ?? [])
                  .filter((a) => !a.limited)
                  .map((a) => (
                    <option key={a.id} value={a.id}>
                      {a.fullName}
                      {a.status === 'Suspended' ? ` (${t('agents.status.Suspended')})` : ''}
                    </option>
                  ))}
              </select>
            )}
          </Field>
        )}
      </div>
      {!portal && (
        <small id={hintId} className="muted">
          {agentChanged ? t('students.form.agentChangeHint') : t('students.form.agentHint')}
        </small>
      )}
    </div>
  )
}

/** The first step of registering, or going back to it. */
export function StudentDetailsStep({
  portal,
  student,
  onSaved,
}: {
  portal: boolean
  student?: RegisteredStudent
  onSaved: (id: string) => void
}) {
  const { t } = useTranslation()
  const details = useStudentDetails(portal, student, { degree: true, passport: true }, onSaved)

  function onSubmit(e: FormEvent) {
    e.preventDefault()
    details.submit()
  }

  return (
    <form onSubmit={onSubmit} noValidate>
      <section className="card">
        <StudentFields portal={portal} student={student} form={details.form} change={details.change} fields={details.fields} errors={details.error?.fields} complete />
      </section>
      <footer className="register-foot">
        {details.error ? (
          <span className="paper-error" role="alert">
            <FormError error={details.error} />
          </span>
        ) : (
          <span className="muted">{!student && t('applications.register.savedAsYouGo')}</span>
        )}
        <button type="submit" className="btn primary" disabled={details.saving}>
          {t('applications.register.toPapers')}
        </button>
      </footer>
    </form>
  )
}

/** Correcting a student's details from their page. */
export function EditStudentDialog({
  open,
  portal = false,
  student,
  onClose,
}: {
  open: boolean
  portal?: boolean
  student: RegisteredStudent
  onClose: () => void
}) {
  const { t } = useTranslation()
  const details = useStudentDetails(portal, student, { degree: false, passport: portal }, onClose)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) details.reset()
  }

  return (
    <Dialog
      open={open}
      title={t('students.form.editTitle')}
      submitLabel={t('common.save')}
      submitting={details.saving}
      noValidate
      onSubmit={details.submit}
      onClose={onClose}
    >
      {details.error && (
        <p className="notice" role="alert">
          <FormError error={details.error} />
        </p>
      )}
      <StudentFields portal={portal} student={student} form={details.form} change={details.change} fields={details.fields} errors={details.error?.fields} complete={false} />
    </Dialog>
  )
}
