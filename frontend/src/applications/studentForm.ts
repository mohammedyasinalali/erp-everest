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

export type StudentFormError = { text: string; studentId?: string }

export function studentSaveError(err: unknown, t: TFunction): StudentFormError {
  const duplicate = duplicateMessage(err, t)
  if (duplicate) return duplicate
  if (err instanceof ApiError && err.code === 'passport_change_needs_review') return { text: t('applications.passportLocked') }
  return { text: err instanceof ApiError && err.status === 400 ? t('students.form.invalid') : t('common.saveError') }
}
