import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useSavePortalStudent } from '../../applications/api'
import type { PortalSaveStudent, PortalStudentProfile } from '../../applications/types'
import { duplicateMessage } from '../../applications/text'
import { CountrySelect } from '../../applications/ui'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'

type Form = Record<keyof PortalSaveStudent, string>

function emptyForm(s?: PortalStudentProfile): Form {
  return {
    fullName: s?.fullName ?? '',
    nationality: s?.nationality ?? '',
    passportNumber: s?.passportNumber ?? '',
    passportCountry: s?.passportCountry ?? '',
    birthDate: s?.birthDate ?? '',
    phone: s?.phone ?? '',
    email: s?.email ?? '',
  }
}

/** The agent opens a student's file, or fixes it. A passport on file is changed only by Everest's admissions. */
export default function PortalStudentFormDialog({
  open,
  student,
  onClose,
  onSaved,
}: {
  open: boolean
  student?: PortalStudentProfile
  onClose: () => void
  onSaved: (student: PortalStudentProfile) => void
}) {
  const { t } = useTranslation()
  const save = useSavePortalStudent(student?.id)
  const [form, setForm] = useState(() => emptyForm(student))
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm(emptyForm(student))
      setError(null)
    }
  }

  const locked = !!student?.passportNumber
  const set = (key: keyof Form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))

  function submit() {
    const orNull = (v: string) => (v.trim() ? v.trim() : null)
    if (!form.passportNumber.trim()) return setError(t('applications.passportRequired'))
    if (!form.passportCountry) return setError(t('applications.passportCountryRequired'))
    save.mutate(
      {
        fullName: form.fullName.trim(),
        nationality: orNull(form.nationality),
        passportNumber: orNull(form.passportNumber),
        passportCountry: form.passportCountry || null,
        birthDate: form.birthDate || null,
        phone: orNull(form.phone),
        email: orNull(form.email),
      },
      {
        onSuccess: onSaved,
        onError: (err) =>
          setError(
            duplicateMessage(err, t)?.text ??
              (err instanceof ApiError && err.code === 'passport_change_needs_review'
                ? t('applications.passportLocked')
                : err instanceof ApiError && err.status === 400
                  ? t('students.form.invalid')
                  : t('common.saveError')),
          ),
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
      <label className="field">
        <span>{t('students.form.fullName')}</span>
        <input required maxLength={200} value={form.fullName} onChange={set('fullName')} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('students.form.passport')}</span>
          <input dir="ltr" required maxLength={50} value={form.passportNumber} onChange={set('passportNumber')} readOnly={locked} />
        </label>
        {locked ? (
          <label className="field">
            <span>{t('applications.passportCountry')}</span>
            <input readOnly value={form.passportCountry} />
          </label>
        ) : (
          <CountrySelect
            required
            label={t('applications.passportCountry')}
            value={form.passportCountry}
            onChange={(code) => setForm((f) => ({ ...f, passportCountry: code }))}
          />
        )}
      </div>
      {locked && <small className="muted">{t('applications.passportLockedAgent')}</small>}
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
    </Dialog>
  )
}
