import type { TFunction } from 'i18next'
import { isolated } from '../lib/format'
import type { AttendanceMatter, AttendanceRow } from './types'

/** "2026-11-16T09:05:00" or "09:05:00" → "09:05": already the company's local time. */
export const clock = (at: string) => (at.includes('T') ? at.slice(11, 16) : at.slice(0, 5))

/** The spaces don't break, so a shift stays on one line in a narrow table. */
export const span = (from: string, to: string) => isolated(`${clock(from)}\u00a0–\u00a0${clock(to)}`)

/** 25 → "25 min", 85 → "1 h 25 min". */
export function duration(t: TFunction, minutes: number): string {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  if (h === 0) return t('attendance.minutes', { count: m })
  const hours = t('attendance.hours', { count: h })
  return m === 0 ? hours : t('attendance.hoursMinutes', { hours, minutes: t('attendance.minutes', { count: m }) })
}

export function weekday(iso: string, lang: string): string {
  return new Intl.DateTimeFormat(lang, { weekday: 'long', timeZone: 'UTC' }).format(new Date(`${iso}T00:00:00Z`))
}

/** How much of a matter there was that day; null when it didn't happen. */
export function amountOf(row: AttendanceRow, matter: AttendanceMatter): number | null {
  if (matter === 'Late') return row.lateMinutes || null
  if (matter === 'EarlyLeave') return row.earlyMinutes || null
  if (matter === 'Overtime') return row.overtimeMinutes || null
  return null
}

export function matterText(t: TFunction, row: AttendanceRow, matter: AttendanceMatter): string {
  const minutes = amountOf(row, matter)
  return minutes === null ? t(`attendance.matters.${matter}`) : `${t(`attendance.matters.${matter}`)} ${duration(t, minutes)}`
}
