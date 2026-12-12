import type { TFunction } from 'i18next'
import { formatDate } from '../lib/format'
import type { DocumentItem, DocumentState } from './types'

const pills: Record<DocumentState, string> = { EndingSoon: 'warn', Ended: 'rejected', Active: 'info', Open: 'muted' }

export function statePill(state: DocumentState): string {
  return `pill ${pills[state]}`
}

export function stateText(t: TFunction, item: DocumentItem): string {
  return item.state === 'EndingSoon' ? t('library.endsIn', { count: item.daysLeft ?? 0 }) : t(`library.states.${item.state}`)
}

/** "1 March 2026 – 1 March 2027", "from …" without an end, or nothing without dates. */
export function dateRange(t: TFunction, lang: string, startsOn: string | null, endsOn: string | null): string {
  const show = (iso: string) => formatDate(iso, lang, { withYear: true })
  if (startsOn && endsOn) return `${show(startsOn)} – ${show(endsOn)}`
  if (startsOn) return t('library.from', { date: show(startsOn) })
  return endsOn ? t('library.until', { date: show(endsOn) }) : ''
}
