import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'
import type { Degree } from '../programs/types'
import type { SaveStudentRequest } from '../students/types'
import { duplicateMessage } from './text'
import type { Gender, RegisteredStudent } from './types'

export type StudentForm = Record<keyof SaveStudentRequest, string>

export function studentForm(s?: RegisteredStudent): StudentForm {
  return {
    firstName: s?.firstName ?? '',
    lastName: s?.lastName ?? '',
    nationality: s?.nationality ?? '',
    passportNumber: s?.passportNumber ?? '',
    passportCountry: s?.passportCountry ?? '',
    birthDate: s?.birthDate ?? '',
    phone: s?.phone ?? '',
    email: s?.email ?? '',
    agentId: s?.agent?.id ?? '',
    degree: s ? (s.applicant.degree ?? '') : 'Bachelor',
    gender: s?.applicant.gender ?? '',
    fatherName: s?.applicant.fatherName ?? '',
    motherName: s?.applicant.motherName ?? '',
  }
}

export function studentBody(form: StudentForm): SaveStudentRequest {
  const orNull = (v: string) => (v.trim() ? v.trim() : null)
  return {
    firstName: form.firstName.trim(),
    lastName: form.lastName.trim(),
    nationality: orNull(form.nationality),
    passportNumber: orNull(form.passportNumber),
    passportCountry: form.passportNumber.trim() ? form.passportCountry || null : null,
    birthDate: form.birthDate || null,
    phone: orNull(form.phone),
    email: orNull(form.email),
    agentId: form.agentId || null,
    degree: (form.degree || null) as Degree | null,
    gender: (form.gender || null) as Gender | null,
    fatherName: orNull(form.fatherName),
    motherName: orNull(form.motherName),
  }
}

/** The same rule as the API: at least five letters and digits. */
export const passportTooShort = (number: string) => number.replace(/[^\p{L}\p{N}]/gu, '').length < 5

export function studentRefusal(err: unknown, t: TFunction): FormProblem & { studentId?: string } {
  const duplicate = duplicateMessage(err, t)
  if (duplicate) return { ...duplicate, fields: { passportNumber: t('students.form.errors.passportTaken') } }
  if (err instanceof ApiError && err.code === 'passport_change_needs_review') return { fields: { passportNumber: t('applications.passportLocked') } }
  // The form doesn't offer what these refuse: they only show when the rights changed while it was open.
  if (err instanceof ApiError && err.code === 'agent_move_needs_management') return { text: t('students.form.agentLocked') }
  if (err instanceof ApiError && (err.code === 'student_edit_not_allowed' || err.code === 'student_create_not_allowed'))
    return { text: t('students.form.notAllowed') }
  return refused(err, t, {
    passportNumber: t('students.form.errors.passportNumber'),
    passportCountry: t('applications.passportCountryRequired'),
    email: t('form.badEmail'),
    agentId: t('form.needsChoice'),
  })
}
