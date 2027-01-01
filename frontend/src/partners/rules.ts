import type { TFunction } from 'i18next'
import { countryName } from '../applications/text'
import { formatMoney, parseAmount, type Currency } from '../lib/format'
import type { AgreementRule, RateKind } from './types'

export function rateText(v: { rateKind: RateKind; rate: number; currency: Currency }, lang: string) {
  return v.rateKind === 'Percent' ? `${v.rate}%` : formatMoney({ amount: v.rate, currency: v.currency }, lang)
}

/**
 * Which students a rule is about: "Bahçeşehir · Syria, Iraq · Master · Engineering"; every student when nothing narrows
 * it. `universities` names the ones the version covers.
 */
export function ruleText(
  rule: Omit<AgreementRule, 'rate'>,
  t: TFunction,
  lang: string,
  universities: { id: string; name: string }[] = [],
): string {
  const list = new Intl.ListFormat(lang, { type: 'unit' })
  const parts = [
    (rule.universities ?? []).flatMap((id) => universities.find((u) => u.id === id)?.name ?? []),
    rule.nationalities.map((c) => countryName(c, lang)),
    rule.degrees.map((d) => t(`programs.degrees.${d}`)),
    rule.faculties,
    rule.languages.map((l) => t(`programs.languages.${l}`)),
    rule.terms.map((x) => t(`applications.terms.${x}`)),
  ].filter((p) => p.length > 0)
  return parts.length === 0 ? t('partners.rules.everyone') : parts.map((p) => list.format(p)).join(' · ')
}

/** A rule as typed. */
export interface RuleDraft extends Omit<AgreementRule, 'rate'> {
  key: number
  rate: string
  universities: string[]
}

let nextKey = 0

export function ruleDraft(rule?: AgreementRule): RuleDraft {
  return {
    nationalities: [], degrees: [], faculties: [], languages: [], terms: [], rateKind: 'Percent',
    ...rule,
    universities: rule?.universities ?? [],
    key: nextKey++,
    rate: rule?.rate ? String(rule.rate) : '',
  }
}

export function toRule(draft: RuleDraft): AgreementRule {
  const { nationalities, degrees, faculties, languages, terms, rateKind, universities } = draft
  return { nationalities, degrees, faculties, languages, terms, rateKind, rate: parseAmount(draft.rate) ?? 0, universities }
}
