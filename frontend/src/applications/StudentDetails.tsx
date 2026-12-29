import { useId, useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../agents/api'
import { useAuth } from '../auth/context'
import { can } from '../auth/types'
import Dialog from '../components/Dialog'
import Form, { FormAlert, type FormProblem } from '../components/Form'
import { degrees } from '../programs/types'
import { useSaveStudent } from '../students/api'
import { useSavePortalStudent } from './api'
import { passportTooShort, studentBody, studentForm, studentRefusal, type StudentForm } from './studentForm'
import { countryName } from './text'
import type { RegisteredStudent } from './types'
import { CountrySelect } from './ui'

/** A student's details: their state, checks and saving, for staff and (with `portal`) for agents. */
function useStudentDetails(portal: boolean, student: RegisteredStudent | undefined, onSaved: (id: string) => void) {
  const { t } = useTranslation()
  const staffSave = useSaveStudent(student?.id)
  const portalSave = useSavePortalStudent(student?.id)
  const [form, setForm] = useState(() => studentForm(student))
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function check() {
    const passport = form.passportNumber.trim()
    return {
      passportNumber: passport && passportTooShort(passport) && t('students.form.errors.passportNumber'),
      passportCountry: passport && !form.passportCountry && t('applications.passportCountryRequired'),
    }
  }

  function submit() {
    setProblem(null)
    const { agentId, ...body } = studentBody(form)
    const done = {
      onSuccess: (saved: { id: string }) => onSaved(saved.id),
      onError: (err: unknown) => {
        const { studentId, text, fields } = studentRefusal(err, t)
        const link = studentId && <Link to={`/students/${studentId}`}>{t('applications.duplicate.open')}</Link>
        setProblem({ fields, text: link ? <>{text} {link}</> : text })
      },
    }
    if (portal) portalSave.mutate(body, done)
    else staffSave.mutate({ ...body, agentId }, done)
  }

  function reset() {
    setForm(studentForm(student))
    setProblem(null)
  }

  return { form, setForm, check, problem, submit, reset, saving: staffSave.isPending || portalSave.isPending }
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
  const { t, i18n } = useTranslation()
  const agents = useAgents('All', '', { enabled: !portal })
  const hintId = useId()
  const set = (key: keyof StudentForm) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))
  // A passport already on file is changed by admissions after checking it (R01-01).
  const locked = !!student?.passportNumber && !student.canChangePassport
  // Direct students belong to sales: a market manager's come through one of their agents.
  const user = useAuth().state.user
  const needsAgent = !portal && user?.position === 'MarketManager' && !can(user, 'students.direct') && (!student || !!student.agent)
  const pickable = (agents.data ?? []).filter((a) => !a.limited)
  // The student's own agent may be one the viewer doesn't see.
  const hiddenAgent = student?.agent && agents.data && !pickable.some((a) => a.id === student.agent!.id) ? student.agent : null
  const agentChanged = student && (student.agent?.id ?? '') !== form.agentId
  // Once the student has applied, whose student this is isn't a correction any more (R03-03).
  const agentLocked = !!student && !student.canMoveAgent

  return (
    <>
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
              />
              <span>{t(`programs.degrees.${d}`)}</span>
            </label>
          ))}
        </div>
      </fieldset>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.firstName')}</span>
          <input name="firstName" required maxLength={100} value={form.firstName} onChange={set('firstName')} placeholder={t('students.form.asInPassport')} />
        </label>
        <label className="field">
          <span>{t('students.form.lastName')}</span>
          <input name="lastName" required maxLength={99} value={form.lastName} onChange={set('lastName')} placeholder={t('students.form.asInPassport')} />
        </label>
      </div>
      {locked ? (
        // Without the right to change it, the passport on file is just shown.
        <div className="field-row">
          <div className="field">
            <span>{t('students.form.passport')}</span>
            <p className="field-text" dir="ltr">
              {form.passportNumber}
            </p>
          </div>
          <div className="field">
            <span>{t('applications.passportCountry')}</span>
            <p className="field-text">{countryName(form.passportCountry, i18n.language)}</p>
          </div>
        </div>
      ) : (
        <div className="field-row">
          <label className="field">
            <span>{t('students.form.passport')}</span>
            <input
              name="passportNumber"
              dir="ltr"
              required={complete || portal}
              maxLength={50}
              value={form.passportNumber}
              onChange={set('passportNumber')}
            />
          </label>
          <CountrySelect
            required={complete || portal}
            label={t('applications.passportCountry')}
            value={form.passportCountry}
            onChange={(code) => setForm((f) => ({ ...f, passportCountry: code }))}
          />
        </div>
      )}
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.nationality')}</span>
          <input name="nationality" maxLength={100} value={form.nationality} onChange={set('nationality')} />
        </label>
        <label className="field">
          <span>{t('applications.birthDate')}</span>
          <input name="birthDate" type="date" value={form.birthDate} onChange={set('birthDate')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.phone')}</span>
          <input name="phone" dir="ltr" type="tel" maxLength={40} value={form.phone} onChange={set('phone')} />
        </label>
        <label className="field">
          <span>{t('students.form.email')}</span>
          <input name="email" dir="ltr" type="email" maxLength={254} value={form.email} onChange={set('email')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.fatherName')}</span>
          <input name="fatherName" maxLength={200} value={form.fatherName} onChange={set('fatherName')} />
        </label>
        <label className="field">
          <span>{t('students.form.motherName')}</span>
          <input name="motherName" maxLength={200} value={form.motherName} onChange={set('motherName')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.gender')}</span>
          <select name="gender" value={form.gender} onChange={set('gender')}>
            <option value="">—</option>
            <option value="Male">{t('students.form.genders.Male')}</option>
            <option value="Female">{t('students.form.genders.Female')}</option>
          </select>
        </label>
        {!portal && agentLocked && (
          <div className="field">
            <span>{t('students.form.agent')}</span>
            <p className="field-text" aria-describedby={hintId}>
              {student.agent?.name ?? t('students.form.noAgent')}
            </p>
          </div>
        )}
        {!portal && !agentLocked && (
          <label className="field">
            <span>{t('students.form.agent')}</span>
            <select name="agentId" required={needsAgent} value={form.agentId} onChange={set('agentId')} aria-describedby={hintId}>
              <option value="" disabled={needsAgent}>
                {needsAgent ? t('users.form.pickAgent') : t('students.form.noAgent')}
              </option>
              {hiddenAgent && <option value={hiddenAgent.id}>{hiddenAgent.name}</option>}
              {pickable.map((a) => (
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
          {agentLocked
            ? t('students.form.agentLocked')
            : agentChanged
              ? t('students.form.agentChangeHint')
              : needsAgent
                ? t('students.form.agentNeeded')
                : t('students.form.agentHint')}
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
  const details = useStudentDetails(portal, student, onSaved)

  return (
    <Form onSubmit={details.submit} check={details.check} problem={details.problem} ownAlert>
      <section className="card">
        <StudentFields portal={portal} student={student} form={details.form} setForm={details.setForm} complete />
      </section>
      <footer className="register-foot">
        <FormAlert className="paper-error" otherwise={<span className="muted">{!student && t('applications.register.savedAsYouGo')}</span>} />
        <button type="submit" className="btn primary" disabled={details.saving}>
          {t('applications.register.toPapers')}
        </button>
      </footer>
    </Form>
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
  const details = useStudentDetails(portal, student, onClose)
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
      check={details.check}
      problem={details.problem}
      onSubmit={details.submit}
      onClose={onClose}
    >
      <StudentFields portal={portal} student={student} form={details.form} setForm={details.setForm} complete={false} />
    </Dialog>
  )
}
