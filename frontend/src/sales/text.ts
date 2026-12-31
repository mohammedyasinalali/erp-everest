import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'

/**
 * A cashback that, with the agent's share, would pass Everest's commission on the application (R05-02). What is left
 * comes only to those who see commissions.
 */
function cashbackExceeds(err: ApiError, t: TFunction): string {
  const { available, currency } = err.details
  if (typeof available !== 'number') return t('sales.errors.cashbackExceeds')
  return available > 0 ? t('sales.errors.cashbackRoom', { available: `${available} ${String(currency)}` }) : t('sales.errors.cashbackNone')
}

/** Why a change to an inquiry was refused, by field. */
export function leadProblem(err: unknown, t: TFunction): FormProblem {
  if (err instanceof ApiError) {
    if (err.code === 'cashback_exceeds') return { fields: { cashback: cashbackExceeds(err, t) } }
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
    if (err.code === 'cashback_exceeds') return cashbackExceeds(err, t)
    if (err.code === 'stale') return t('sales.errors.stale')
    if (err.status === 403) return t('sales.errors.forbidden')
    if (err.status === 400) return t('sales.errors.closed')
  }
  return t('common.saveError')
}
