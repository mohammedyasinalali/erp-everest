import { currencies, type Currency } from '../lib/format'
import type { Booking } from './types'

/** The budgets page with the overrun request open for that centre, month, currency and amount (from a 409 over_budget). */
export function overrunLink(d: { costCentreId?: string; overBy?: number; currency?: Currency; month?: string }) {
  const q = new URLSearchParams()
  if (d.month) q.set('month', d.month.slice(0, 7))
  if (d.costCentreId) q.set('ask', d.costCentreId)
  if (d.currency) q.set('currency', d.currency)
  if (d.overBy !== undefined) q.set('amount', String(d.overBy))
  const s = q.toString()
  return `/treasury/budgets${s ? `?${s}` : ''}`
}

/** The overrun request a link opened, if any: see overrunLink. */
export function overrunAsked(params: URLSearchParams): { centreId: string; currency?: Currency; amount?: string } | null {
  const centreId = params.get('ask')
  if (!centreId) return null
  const currency = params.get('currency')
  const amount = params.get('amount')
  return {
    centreId,
    currency: currencies.find((c) => c === currency),
    amount: amount && /^\d+(\.\d{1,2})?$/.test(amount) ? amount : undefined,
  }
}

export const noBooking: Booking = { costCentreId: '', spendingClass: '', registration: '' }

/** What a booking is missing, as the text to show: the API would refuse it, so it's caught before sending. */
export function bookingProblem(b: Booking, required: boolean): 'centreNeeded' | 'classNeeded' | null {
  if (b.costCentreId === '') return required ? 'centreNeeded' : null
  return b.spendingClass === '' ? 'classNeeded' : null
}

/** Puts a booking on a movement's form; nothing when it isn't booked. */
export function appendBooking(form: FormData, b: Booking) {
  if (!b.costCentreId) return
  form.append('costCentreId', b.costCentreId)
  form.append('spendingClass', b.spendingClass)
  if (b.registration.trim()) form.append('registration', b.registration.trim())
}

/** A booking as JSON fields for an obligation. */
export function bookingBody(b: Booking) {
  return b.costCentreId
    ? { costCentreId: b.costCentreId, spendingClass: b.spendingClass || null, registration: b.registration.trim() || null }
    : { costCentreId: null, spendingClass: null, registration: null }
}
