import { useId, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../agents/api'
import Dialog from '../components/Dialog'
import { degrees } from '../programs/types'
import { useSaveStudent } from '../students/api'
import { useSavePortalStudent } from './api'
import { studentBody, studentForm, studentSaveError, type StudentForm, type StudentFormError } from './studentForm'
import type { RegisteredStudent } from './types'
import { CountrySelect } from './ui'

/** A student's details: their state, checks and saving, for staff and (with `portal`) for agents. */
function useStudentDetails(portal: boolean, student: RegisteredStudent | undefined, passportRequired: boolean, onSaved: (id: string) => void) {
  const { t } = useTranslation()
  const staffSave = useSaveStudent(student?.id)
  const portalSave = useSavePortalStudent(student?.id)
  const [form, setForm] = useState(() => studentForm(student))
  const [error, setError] = useState<StudentFormError | null>(null)

  function submit() {
    if (passportRequired && !form.passportNumber.trim()) return setError({ text: t('applications.passportRequired') })
    if (form.passportNumber.trim() && !form.passportCountry) return setError({ text: t('applications.passportCountryRequired') })
    setError(null)
    const { agentId, ...body } = studentBody(form)
    const done = {
      onSuccess: (saved: { id: string }) => onSaved(saved.id),
      onError: (err: unknown) => setError(studentSaveError(err, t)),
    }
    if (portal) portalSave.mutate(body, done)
    else staffSave.mutate({ ...body, agentId }, done)
  }

  function reset() {
    setForm(studentForm(student))
    setError(null)
  }

  return { form, setForm, error, submit, reset, saving: staffSave.isPending || portalSave.isPending }
}

function FormError({ error }: { error: StudentFormError }) {
  const { t } = useTranslation()
  return (
    <>
      {error.text} {error.studentId && <Link to={`/students/${error.studentId}`}>{t('applications.duplicate.open')}</Link>}
    </>
  )
}

function StudentFields({
  portal,
  student,
  form,
  setForm,
  complete,
}: {
  portal: boolean
  student?: RegisteredStudent
  form: StudentForm
  setForm: (update: (form: StudentForm) => StudentForm) => void
  /** Registering: the passport and the degree are needed to go on. */
  complete: boolean
}) {
  const { t } = useTranslation()
  const agents = useAgents('All', '', { enabled: !portal })
  const hintId = useId()
  const set = (key: keyof StudentForm) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))
  // A passport already on file is changed by admissions after checking it (R01-01).
  const locked = !!student?.passportNumber && !student.canChangePassport
  const agentChanged = student && (student.agent?.id ?? '') !== form.agentId

  return (
    <>
      <fieldset className="field choice">
        <legend>{t('students.form.degree')}</legend>
        <div className="choices">
          {degrees.map((d) => (
            <label key={d}>
              <input type="radio" name="degree" value={d} required={complete} checked={form.degree === d} onChange={set('degree')} />
              <span>{t(`programs.degrees.${d}`)}</span>
            </label>
          ))}
        </div>
      </fieldset>
      <label className="field">
        <span>{t('students.form.fullName')}</span>
        <input required maxLength={200} value={form.fullName} onChange={set('fullName')} placeholder={t('students.form.asInPassport')} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.passport')}</span>
          <input
            dir="ltr"
            required={complete || portal}
            maxLength={50}
            value={form.passportNumber}
            onChange={set('passportNumber')}
            readOnly={locked}
          />
        </label>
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
            onChange={(code) => setForm((f) => ({ ...f, passportCountry: code }))}
          />
        )}
      </div>
      {locked && <small className="muted">{t(portal ? 'applications.passportLockedAgent' : 'applications.passportLockedHint')}</small>}
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.nationality')}</span>
          <input maxLength={100} value={form.nationality} onChange={set('nationality')} />
        </label>
        <label className="field">
          <span>{t('applications.birthDate')}</span>
          <input type="date" value={form.birthDate} onChange={set('birthDate')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.phone')}</span>
          <input dir="ltr" type="tel" maxLength={40} value={form.phone} onChange={set('phone')} />
        </label>
        <label className="field">
          <span>{t('students.form.email')}</span>
          <input dir="ltr" type="email" maxLength={254} value={form.email} onChange={set('email')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.fatherName')}</span>
          <input maxLength={200} value={form.fatherName} onChange={set('fatherName')} />
        </label>
        <label className="field">
          <span>{t('students.form.motherName')}</span>
          <input maxLength={200} value={form.motherName} onChange={set('motherName')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.gender')}</span>
          <select value={form.gender} onChange={set('gender')}>
            <option value="">—</option>
            <option value="Male">{t('students.form.genders.Male')}</option>
            <option value="Female">{t('students.form.genders.Female')}</option>
          </select>
        </label>
        {!portal && (
          <label className="field">
            <span>{t('students.form.agent')}</span>
            <select value={form.agentId} onChange={set('agentId')} aria-describedby={hintId}>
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
          </label>
        )}
      </div>
      {!portal && (
        <small id={hintId} className="muted">
          {agentChanged ? t('students.form.agentChangeHint') : t('students.form.agentHint')}
        </small>
      )}
    </>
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
  const details = useStudentDetails(portal, student, true, onSaved)

  function onSubmit(e: FormEvent) {
    e.preventDefault()
    details.submit()
  }

  return (
    <form onSubmit={onSubmit}>
      <section className="card">
        <StudentFields portal={portal} student={student} form={details.form} setForm={details.setForm} complete />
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
  const details = useStudentDetails(portal, student, portal, onClose)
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
      onSubmit={details.submit}
      onClose={onClose}
    >
      {details.error && (
        <p className="notice" role="alert">
          <FormError error={details.error} />
        </p>
      )}
      <StudentFields portal={portal} student={student} form={details.form} setForm={details.setForm} complete={false} />
    </Dialog>
  )
}
