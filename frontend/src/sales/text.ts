import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'

/** Why a change to an inquiry was refused, by field. */
export function leadProblem(err: unknown, t: TFunction): FormProblem {
  if (err instanceof ApiError) {
    if (err.code === 'stale') return { text: t('sales.errors.stale') }
    if (err.status === 403) return { text: t('sales.errors.forbidden') }
  }
  return refused(err, t, {
    lead: t('sales.errors.closed'),
    consultantId: t('sales.errors.consultant'),
    passportNumber: t('students.form.errors.passportNumber'),
    passportCountry: t('sales.errors.country'),
    programId: t('sales.errors.program'),
    price: t('sales.errors.price'),
    cashback: t('sales.errors.cashback'),
    validUntil: t('sales.errors.validUntil'),
  })
}

/** The same in one line, for a button that isn't in a form. */
export function leadRefusal(err: unknown, t: TFunction): string {
  if (err instanceof ApiError) {
    if (err.code === 'stale') return t('sales.errors.stale')
    if (err.status === 403) return t('sales.errors.forbidden')
    if (err.status === 400) return t('sales.errors.closed')
  }
  return t('common.saveError')
}
