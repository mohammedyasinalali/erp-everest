import type { TFunction } from 'i18next'
import type { GrantDetail, GrantTerms } from './types'

/** What a grant came with and covers, as typed. */
export interface TermsDraft {
  partnerId: string
  agreementId: string
  allowedAttempts: string
  faculties: string
  exceptions: string
  language: string
  validUntil: string
  sourceReference: string
  note: string
}

export const emptyTerms: TermsDraft = {
  partnerId: '', agreementId: '', allowedAttempts: '', faculties: '', exceptions: '', language: '', validUntil: '', sourceReference: '', note: '',
}

export const termsDraft = (d: GrantDetail): TermsDraft => ({
  partnerId: d.grant.partnerId ?? '',
  agreementId: d.agreement?.id ?? '',
  allowedAttempts: d.allowedAttempts === null ? '' : String(d.allowedAttempts),
  faculties: d.grant.faculties ?? '',
  exceptions: d.exceptions ?? '',
  language: d.grant.language ?? '',
  validUntil: d.grant.validUntil ?? '',
  sourceReference: d.sourceReference ?? '',
  note: d.note ?? '',
})

const attempts = (text: string) => (/^\d+$/.test(text.trim()) && Number(text) >= 1 && Number(text) <= 100 ? Number(text) : null)

export const termsCheck = (d: Pick<TermsDraft, 'allowedAttempts'>, t: TFunction) => ({
  allowedAttempts: !!d.allowedAttempts.trim() && attempts(d.allowedAttempts) === null && t('grants.errors.fields.allowedAttempts'),
})

export function termsBody(d: TermsDraft): GrantTerms {
  const text = (s: string) => s.trim() || null
  return {
    partnerId: d.partnerId || null,
    agreementId: d.agreementId || null,
    allowedAttempts: attempts(d.allowedAttempts),
    faculties: text(d.faculties),
    exceptions: text(d.exceptions),
    language: text(d.language),
    validUntil: d.validUntil || null,
    sourceReference: text(d.sourceReference),
    note: text(d.note),
  }
}
