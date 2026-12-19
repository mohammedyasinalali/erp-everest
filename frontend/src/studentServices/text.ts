import type { TFunction } from 'i18next'
import { ApiError } from '../lib/api'

/** An amount that may be zero (a free service), or null when it isn't a valid amount. Empty means zero. */
export function amountOrZero(value: string): number | null {
  const text = value.trim()
  if (text === '') return 0
  if (!/^(\d+(\.\d{1,2})?|\.\d{1,2})$/.test(text)) return null
  return Number(text)
}

export function serviceError(e: unknown, t: TFunction): string {
  if (e instanceof ApiError) {
    if (e.code === 'service_paid') return t('services.errors.paid')
    if (e.code === 'stale') return t('services.errors.stale')
    if (e.status === 403) return t('services.errors.forbidden')
    const field = ['enrollmentId', 'assignedToId', 'heldById', 'receivedOn', 'returnDue', 'on', 'reason'].find((f) => e.errors[f])
    if (field) return t(`services.errors.fields.${field}`)
    if (e.errors.service) return t('services.errors.priceFixed')
    if (e.status === 400) return t('services.errors.invalid')
  }
  return t('common.saveError')
}
