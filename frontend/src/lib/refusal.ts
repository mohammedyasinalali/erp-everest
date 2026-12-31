import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from './api'

/**
 * What to show when saving failed. A 400 names the fields it refused: `known` says why, by field name, and the others are
 * only marked as not accepted (the server's own texts are in English).
 */
export function refused(err: unknown, t: TFunction, known: Record<string, string> = {}): FormProblem {
  // An account kept for a handover changes only what the management named for it.
  if (err instanceof ApiError && err.code === 'handover_scope') return { text: t('handover.refused') }
  // Cancelled while the page was open: a cancelled registration is kept as it was.
  if (err instanceof ApiError && err.code === 'registration_cancelled') return { text: t('students.enrollment.cancelledKept') }
  if (!(err instanceof ApiError) || err.status !== 400) return { text: t('common.saveError') }
  const names = Object.keys(err.errors).map(fieldName)
  if (names.length === 0) return { text: t('form.refused') }
  return { fields: Object.fromEntries(names.map((name) => [name, known[name] ?? ''])) }
}

/** "Installments[0].DueOn" → "installments[0].dueOn", as the inputs are named. */
const fieldName = (key: string) =>
  key
    .replace(/^\$\.?/, '')
    .split('.')
    .map((part) => part.charAt(0).toLowerCase() + part.slice(1))
    .join('.')
