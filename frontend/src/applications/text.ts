import type { TFunction } from 'i18next'
import { ApiError } from '../lib/api'

/** "SY" → "سوريا" / "Syria" / "Suriye", in the reader's language. */
export function countryName(code: string | null | undefined, lang: string): string {
  if (!code) return ''
  try {
    return new Intl.DisplayNames([lang], { type: 'region' }).of(code) ?? code
  } catch {
    return code
  }
}

/**
 * The message for a duplicate passport (R01-01). Staff learn which file it is, and who is responsible
 * only if allowed; agents only that the student is already registered.
 */
export function duplicateMessage(err: unknown, t: TFunction): { text: string; studentId?: string } | null {
  if (!(err instanceof ApiError) || err.code !== 'duplicate_passport') return null
  const d = err.details
  if (typeof d.studentCode !== 'string') return { text: t('applications.duplicate.agent') }
  // Someone else's student: the code is all they learn.
  if (typeof d.studentName !== 'string') return { text: t('applications.duplicate.hidden', { code: d.studentCode }) }
  const base = t('applications.duplicate.staff', { code: d.studentCode, name: d.studentName })
  const owner =
    d.direct === true
      ? t('applications.duplicate.ownerDirect')
      : typeof d.owner === 'string'
        ? t('applications.duplicate.owner', { owner: d.owner })
        : ''
  return { text: owner ? `${base} ${owner}` : base, studentId: typeof d.studentId === 'string' ? d.studentId : undefined }
}
