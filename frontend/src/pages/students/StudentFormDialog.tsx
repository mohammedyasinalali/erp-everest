import { useId, useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../../agents/api'
import { duplicateMessage } from '../../applications/text'
import { CountrySelect } from '../../applications/ui'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { useSaveStudent } from '../../students/api'
import type { SaveStudentRequest, StudentProfile } from '../../students/types'

type Form = Record<Exclude<keyof SaveStudentRequest, 'agentId'>, string> & { agentId: string }

function emptyForm(student?: StudentProfile): Form {
  return {
    fullName: student?.fullName ?? '',
    nationality: student?.nationality ?? '',
    passportNumber: student?.passportNumber ?? '',
    passportCountry: student?.passportCountry ?? '',
    birthDate: student?.birthDate ?? '',
    phone: student?.phone ?? '',
    email: student?.email ?? '',
    agentId: student?.agent?.id ?? '',
  }
}

/** Add a student, or edit one when `student` is given. */
export default function StudentFormDialog({
  open,
  student,
  onClose,
  onSaved,
}: {
  open: boolean
  student?: StudentProfile
  onClose: () => void
  onSaved: (student: StudentProfile) => void
}) {
  const { t } = useTranslation()
  const save = useSaveStudent(student?.id)
  const agents = useAgents('All', '', { enabled: open })
  const hintId = useId()
  const [form, setForm] = useState(() => emptyForm(student))
  const [wasOpen, setWasOpen] = useState(open)
  const [error, setError] = useState<string | null>(null)
  const [duplicate, setDuplicate] = useState<{ text: string; studentId?: string } | null>(null)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm(emptyForm(student))
      setError(null)
      setDuplicate(null)
    }
  }

  // A passport already on file is changed by admissions after checking it (R01-01).
  const passportLocked = !!student?.passportNumber && !student.canChangePassport

  const set = (key: keyof Form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))
  const agentChanged = student && (student.agent?.id ?? '') !== form.agentId

  function submit() {
    const orNull = (v: string) => (v.trim() ? v.trim() : null)
    if (form.passportNumber.trim() && !form.passportCountry) return setError(t('applications.passportCountryRequired'))
    setDuplicate(null)
    save.mutate(
      {
        fullName: form.fullName.trim(),
        nationality: orNull(form.nationality),
        passportNumber: orNull(form.passportNumber),
        passportCountry: form.passportNumber.trim() ? form.passportCountry || null : null,
        birthDate: form.birthDate || null,
        phone: orNull(form.phone),
        email: orNull(form.email),
        agentId: form.agentId || null,
      },
      {
        onSuccess: onSaved,
        onError: (err) => {
          const dup = duplicateMessage(err, t)
          if (dup) return (setError(null), setDuplicate(dup))
          setError(
            err instanceof ApiError && err.code === 'passport_change_needs_review'
              ? t('applications.passportLocked')
              : err instanceof ApiError && err.status === 400
                ? t('students.form.invalid')
                : t('common.saveError'),
          )
        },
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={student ? t('students.form.editTitle') : t('students.form.addTitle')}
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
      {duplicate && (
        <p className="notice" role="alert">
          {duplicate.text}{' '}
          {duplicate.studentId && <Link to={`/students/${duplicate.studentId}`}>{t('applications.duplicate.open')}</Link>}
        </p>
      )}
      <label className="field">
        <span>{t('students.form.fullName')}</span>
        <input required maxLength={200} value={form.fullName} onChange={set('fullName')} />
      </label>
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
          <span>{t('students.form.passport')}</span>
          <input dir="ltr" maxLength={50} value={form.passportNumber} onChange={set('passportNumber')} readOnly={passportLocked} />
        </label>
        {passportLocked ? (
          <label className="field">
            <span>{t('applications.passportCountry')}</span>
            <input readOnly value={form.passportCountry} />
          </label>
        ) : (
          <CountrySelect
            label={t('applications.passportCountry')}
            value={form.passportCountry}
            onChange={(code) => setForm((f) => ({ ...f, passportCountry: code }))}
          />
        )}
      </div>
      {passportLocked && <small className="muted">{t('applications.passportLockedHint')}</small>}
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
      <label className="field" style={{ marginBottom: 4 }}>
        <span>{t('students.form.agent')}</span>
        <select value={form.agentId} onChange={set('agentId')} aria-describedby={hintId}>
          <option value="">{t('students.form.noAgent')}</option>
          {(agents.data ?? []).filter((a) => !a.limited).map((a) => (
            <option key={a.id} value={a.id}>
              {a.fullName}
              {a.status === 'Suspended' ? ` (${t('agents.status.Suspended')})` : ''}
            </option>
          ))}
        </select>
      </label>
      <small id={hintId} className="muted">
        {agentChanged ? t('students.form.agentChangeHint') : t('students.form.agentHint')}
      </small>
    </Dialog>
  )
}
