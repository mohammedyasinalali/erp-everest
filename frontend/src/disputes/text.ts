import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'

/** Why a dispute request was refused. */
export function disputeProblem(err: unknown, t: TFunction): FormProblem {
  if (err instanceof ApiError) {
    if (err.code && ['no_source', 'commission_paid', 'dispute_settled', 'not_your_dispute', 'stale'].includes(err.code))
      return { text: t(`disputes.errors.${err.code}`) }
    if (err.status === 403) return { text: t('disputes.errors.forbidden') }
  }
  return refused(err, t, { claimantId: t('disputes.errors.claimantId') })
}
