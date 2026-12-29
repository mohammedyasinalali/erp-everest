/** Number, money and date formatting that follows the selected UI language. */

export type Currency = 'USD' | 'EUR' | 'TRY'

export interface Money {
  amount: number
  currency: Currency
}

/** Locale for dates and words. Arabic uses Levantine month names (تشرين الثاني) with Western digits, like the mockups. */
function dateLocale(lang: string): string {
  if (lang === 'ar') return 'ar-SY-u-nu-latn'
  if (lang === 'tr') return 'tr-TR'
  return 'en-GB'
}

/** Money shows as "$1,150" / "€980" / "₺21,500" in Arabic and English, and the Turkish way in Turkish. */
export function formatMoney(money: Money, lang: string): string {
  const whole = Number.isInteger(money.amount)
  // Among Arabic text a leading minus would jump to the other side of its number: the mark keeps it in front.
  return (money.amount < 0 && lang === 'ar' ? '\u200e' : '') + new Intl.NumberFormat(lang === 'tr' ? 'tr-TR' : 'en-US', {
    style: 'currency',
    currency: money.currency,
    currencyDisplay: 'narrowSymbol',
    minimumFractionDigits: whole ? 0 : 2,
    maximumFractionDigits: 2,
  }).format(money.amount)
}

/** Several currencies are listed side by side, never added together. Empty list shows as zero. */
export function formatMoneyList(list: Money[], lang: string, zero: Currency = 'USD'): string {
  if (list.length === 0) return formatMoney({ amount: 0, currency: zero }, lang)
  return list.map((m) => formatMoney(m, lang)).join(' · ')
}

/** Adds amounts per currency (never across currencies), ordered USD, EUR, TRY like the API. */
export function sumByCurrency(list: Money[]): Money[] {
  const order: Currency[] = ['USD', 'EUR', 'TRY']
  return order
    .map((currency) => ({
      currency,
      amount: list.filter((m) => m.currency === currency).reduce((sum, m) => sum + m.amount, 0),
    }))
    .filter((m) => list.some((x) => x.currency === m.currency))
}

/** "2026-11-05" → "5 تشرين الثاني" (year added when it isn't the current one or when asked). */
/** A day, or a timestamp's day in the company's time zone. */
export function formatDate(iso: string, lang: string, options: { withYear?: boolean } = {}): string {
  const [y, m, d] = (iso.includes('T') ? companyDay(iso) : iso).split('-').map(Number)
  const date = new Date(Date.UTC(y, m - 1, d))
  const showYear = options.withYear || y !== new Date().getFullYear()
  return new Intl.DateTimeFormat(dateLocale(lang), {
    day: 'numeric',
    month: 'long',
    year: showYear ? 'numeric' : undefined,
    timeZone: 'UTC',
  }).format(date)
}

export function formatMonth(year: number, month: number, lang: string): string {
  return new Intl.DateTimeFormat(dateLocale(lang), { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(
    new Date(Date.UTC(year, month - 1, 1)),
  )
}

/** Today in the company's time zone (Istanbul), as YYYY-MM-DD. */
export function todayIso(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul' }).format(new Date())
}

/** The company's (Istanbul) calendar day of a timestamp, as YYYY-MM-DD: a UTC slice can be the day before. */
export function companyDay(timestamp: string): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul' }).format(new Date(timestamp))
}

/** The last second of a company (Istanbul, UTC+3 all year) day, as a UTC timestamp: the browser's own zone must not move it. */
export function endOfCompanyDay(day: string): string {
  return new Date(`${day}T23:59:59+03:00`).toISOString()
}

export function isToday(timestamp: string): boolean {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul' }).format(new Date(timestamp)) === todayIso()
}

export const currencies: Currency[] = ['USD', 'EUR', 'TRY']

/**
 * Text put inside a translated sentence with its direction isolated, like <bdi>: "$200" in an Arabic line stays "$200"
 * instead of turning into "200$" where the line wraps.
 */
export const isolated = (text: string) => `⁨${text}⁩`

/**
 * A money amount typed by the user: more than zero with at most two decimals, or null.
 * The decimals are checked on the text, not with `n * 100`, which floating point gets wrong (19.99 * 100 ≠ 1999).
 */
export function parseAmount(value: string): number | null {
  const text = value.trim()
  if (!/^(\d+(\.\d{1,2})?|\.\d{1,2})$/.test(text)) return null
  const n = Number(text)
  return n > 0 ? n : null
}
