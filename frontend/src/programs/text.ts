import type { TFunction } from 'i18next'
import type { Currency } from '../lib/format'
import type { Degree, StudyLanguage } from './types'

/** "$6,500" / "N/A": the same money style as the PDF (Western digits, no decimals unless needed). */
export function fee(amount: number | null, currency: Currency): string {
  if (amount === null || amount === undefined) return 'N/A'
  const symbol = currency === 'USD' ? '$' : currency === 'EUR' ? '€' : '₺'
  return symbol + new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 }).format(amount)
}

/** "بكالوريوس Computer Engineering (إنكليزي)" — mirrors ProgramText.Title on the server. */
export function programTitle(
  t: TFunction,
  lang: string,
  row: { degree: Degree; name: string; language: StudyLanguage; languageNote: string | null },
): string {
  const degree = t(`programs.degrees.${row.degree}`)
  const tongue = row.languageNote ?? t(`programs.languages.${row.language}`)
  if (lang === 'tr') return `${row.name} ${degree} (${tongue})`
  if (lang === 'en') return `${degree} in ${row.name} (${tongue})`
  return `${degree} ${row.name} (${tongue})`
}
