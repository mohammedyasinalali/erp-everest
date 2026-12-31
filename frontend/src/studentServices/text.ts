import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'

/** An amount that may be zero (a free service), or null when it isn't a valid amount. Empty means zero. */
export function amountOrZero(value: string): number | null {
  const text = value.trim()
  if (text === '') return 0
  if (!/^(\d+(\.\d{1,2})?|\.\d{1,2})$/.test(text)) return null
  return Number(text)
}

/** Why the API refused, in words, when it isn't about a field. */
export function serviceError(e: unknown, t: TFunction): string {
  if (e instanceof ApiError) {
    if (e.code === 'service_paid') return t('services.errors.paid')
    if (e.code === 'stale') return t('services.errors.stale')
    if (e.code === 'advance_paid') return t('funding.errors.paid')
    if (e.code === 'advance_cancel_not_allowed') return t('funding.errors.cancelNotAllowed')
    if (e.code === 'finance_only') return t('funding.advanceFinance')
    if (e.code === 'period_closed') return t('treasury.errors.period_closed')
    if (e.status === 403) return t('services.errors.forbidden')
    if (e.errors.file) return t('services.errors.fields.file')
    if (e.status === 400) return t('services.errors.invalid')
  }
  return t('common.saveError')
}

const refusedFields = ['enrollmentId', 'assignedToId', 'heldById', 'receivedOn', 'returnDue', 'on', 'reason', 'responsibleId', 'advanceDueOn'] as const

/** The same for a form, by field. */
export function serviceProblem(e: unknown, t: TFunction): FormProblem {
  if (e instanceof ApiError) {
    if (e.code === 'cashback_not_approved') return { fields: { cashback: t('funding.errors.cashback', { available: e.details.available }) } }
    if (e.code === 'insufficient') return { fields: { locationId: t('treasury.errors.insufficient') } }
    if (e.code === 'exceeds') return { fields: { movementId: t('funding.errors.paymentUsed') } }
    if (e.code || e.status === 403) return { text: serviceError(e, t) }
  }
  return refused(e, t, {
    ...Object.fromEntries(refusedFields.map((f) => [f, t(`services.errors.fields.${f}`)])),
    // Cancelled, or given back, by someone else meanwhile.
    service: t('services.errors.stale'),
    document: t('services.errors.stale'),
    price: t('services.errors.priceFixed'),
    studentShare: t('funding.errors.parts'),
    advance: t('funding.advanceFixed'),
    locationId: t('treasury.errors.location_closed'),
    movementId: t('funding.errors.movement'),
  })
}
