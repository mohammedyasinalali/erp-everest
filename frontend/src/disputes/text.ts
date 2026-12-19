import { ApiError } from '../lib/api'

/** The message for a refused dispute request. */
export function disputeError(err: unknown, t: (key: string) => string): string {
  if (err instanceof ApiError) {
    if (err.code && ['no_source', 'commission_paid', 'dispute_settled', 'not_your_dispute', 'stale'].includes(err.code))
      return t(`disputes.errors.${err.code}`)
    if (err.status === 403) return t('disputes.errors.forbidden')
    if (err.status === 400) return t('disputes.errors.invalid')
  }
  return t('common.saveError')
}
