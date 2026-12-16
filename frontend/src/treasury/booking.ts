import type { Booking } from './types'

export const noBooking: Booking = { costCentreId: '', spendingClass: '', registration: '' }

/** A booking missing its class: the API would refuse it, so it's caught before sending. */
export function bookingIncomplete(b: Booking) {
  return b.costCentreId !== '' && b.spendingClass === ''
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
