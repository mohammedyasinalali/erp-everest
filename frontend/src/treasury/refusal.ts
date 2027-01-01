import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'

const aboutDay = ['period_closed', 'backdate_not_allowed', 'future_date']
const others = [
  'insufficient', 'allocated', 'location_closed', 'commission_held', 'commission_payout', 'commission_debt', 'payroll_debt',
  'payout_approval', 'agent_advance', 'founder_exceeds',
]

/** Why the treasury refused a form: its own rules by code, or the fields it named. `day` is the form's day, when the user can change it. */
export function treasuryRefusal(err: unknown, t: TFunction, known: Record<string, string> = {}, day?: string | false): FormProblem {
  const code = err instanceof ApiError ? (err.code ?? '') : ''
  if (day && aboutDay.includes(code)) return { fields: { [day]: t(`treasury.errors.${code}`) } }
  if (aboutDay.includes(code) || others.includes(code)) return { text: t(`treasury.errors.${code}`) }
  return refused(err, t, known)
}
