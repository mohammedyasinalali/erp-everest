import type { TFunction } from 'i18next'
import { ApiError } from '../lib/api'
import type { Degree } from '../programs/types'
import type { SaveStudentRequest } from '../students/types'
import { duplicateMessage } from './text'
import type { Gender, RegisteredStudent } from './types'

export type StudentForm = Record<keyof SaveStudentRequest, string>

export function studentForm(s?: RegisteredStudent): StudentForm {
  return {
    fullName: s?.fullName ?? '',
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
    fullName: form.fullName.trim(),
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

export type FieldErrors = Partial<Record<keyof StudentForm, string>>

/** What is wrong: under each field, and in one line by the button when it isn't about one field. */
export interface StudentFormError {
  fields: FieldErrors
  text?: string
  studentId?: string
}

/** The same rule as the API: at least five letters and digits. */
const passportTooShort = (number: string) => number.replace(/[^\p{L}\p{N}]/gu, '').length < 5

/** Everything wrong with the form at once, so it isn't corrected one refusal at a time. */
export function checkStudent(form: StudentForm, needs: { degree: boolean; passport: boolean }, t: TFunction): FieldErrors {
  const errors: FieldErrors = {}
  const passport = form.passportNumber.trim()
  if (needs.degree && !form.degree) errors.degree = t('students.form.errors.degree')
  if (!form.fullName.trim()) errors.fullName = t('students.form.errors.fullName')
  if (!passport && needs.passport) errors.passportNumber = t('applications.passportRequired')
  if (passport && passportTooShort(passport)) errors.passportNumber = t('students.form.errors.passportNumber')
  if (!form.passportCountry && (passport || needs.passport)) errors.passportCountry = t('applications.passportCountryRequired')
  if (form.email.trim() && !/^[^\s@]+@[^\s@]+$/.test(form.email.trim())) errors.email = t('students.form.errors.email')
  return errors
}

export function studentSaveError(err: unknown, t: TFunction): StudentFormError {
  const duplicate = duplicateMessage(err, t)
  if (duplicate) return { ...duplicate, fields: { passportNumber: t('students.form.errors.passportTaken') } }
  if (!(err instanceof ApiError)) return { fields: {}, text: t('common.saveError') }
  if (err.code === 'passport_change_needs_review') return { fields: { passportNumber: t('applications.passportLocked') } }
  if (err.status !== 400) return { fields: {}, text: t('common.saveError') }

  // The API names the fields it refused, in its own casing.
  const refused = Object.keys(err.errors).map((key) => key.charAt(0).toLowerCase() + key.slice(1))
  const known = (Object.keys(studentForm()) as (keyof StudentForm)[]).filter((key) => refused.includes(key))
  if (known.length === 0) return { fields: {}, text: t('students.form.invalid') }
  const own: FieldErrors = {
    fullName: t('students.form.errors.fullName'),
    passportNumber: t('students.form.errors.passportNumber'),
    passportCountry: t('applications.passportCountryRequired'),
    email: t('students.form.errors.email'),
    birthDate: t('students.form.errors.birthDate'),
    agentId: t('students.form.errors.agentId'),
  }
  return { fields: Object.fromEntries(known.map((key) => [key, own[key] ?? t('students.form.errors.other')])) }
}
