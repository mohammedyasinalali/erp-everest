import type { IntakeTerm } from '../applications/types'
import type { Currency, Money } from '../lib/format'
import type { Degree, StudyLanguage } from '../programs/types'

export type PartnerKind = 'University' | 'Company'
export type AgreementStatus = 'Draft' | 'Active' | 'Ended'
export type EffectiveBasis = 'ApplicationDate' | 'PaymentDate' | 'RegistrationDate'
export type CommissionBase = 'TuitionFee' | 'AmountPaid'
export type RateKind = 'Percent' | 'FixedAmount'
export type CollectionType = 'Cash' | 'RestrictedBalance' | 'Scholarships'
export type EligibilityCondition =
  | 'PaymentProof'
  | 'AcceptanceCode'
  | 'EnrollmentConfirmed'
  | 'LanguagePassed'
  | 'FirstYearOnly'
  | 'Reconciled'

export const effectiveBases: EffectiveBasis[] = ['ApplicationDate', 'PaymentDate', 'RegistrationDate']
export const commissionBases: CommissionBase[] = ['TuitionFee', 'AmountPaid']
export const rateKinds: RateKind[] = ['Percent', 'FixedAmount']
export const collectionTypes: CollectionType[] = ['Cash', 'RestrictedBalance', 'Scholarships']
export const eligibilityConditions: EligibilityCondition[] = [
  'PaymentProof',
  'AcceptanceCode',
  'EnrollmentConfirmed',
  'LanguagePassed',
  'FirstYearOnly',
  'Reconciled',
]

export interface NamedRef {
  id: string
  name: string
}

export interface AgreementDiscount {
  label: string
  kind: RateKind
  value: number
}

/** The commission of some of the agreement's students. An empty list doesn't narrow it; the first rule that fits decides. */
export interface AgreementRule {
  /** Two-letter codes of the passport's country. */
  nationalities: string[]
  degrees: Degree[]
  faculties: string[]
  languages: StudyLanguage[]
  terms: IntakeTerm[]
  rateKind: RateKind
  rate: number
  /** On a company's agreement: the universities the rule is for, of those the version covers. Empty or missing: all of them. */
  universities?: string[]
}

export interface PartnerRow {
  id: string
  name: string
  kind: PartnerKind
  country: string | null
  activeVersion: number | null
  activeSince: string | null
  hasDraft: boolean
  universities: number
}

export interface AgreementView {
  id: string
  version: number
  status: AgreementStatus
  effectiveFrom: string
  effectiveBasis: EffectiveBasis
  endsOn: string | null
  currency: Currency
  base: CommissionBase
  rateKind: RateKind
  /** 0 when the rules decide. */
  rate: number
  rules: AgreementRule[]
  exclusive: boolean
  discounts: AgreementDiscount[]
  conditions: EligibilityCondition[]
  collection: CollectionType
  universities: NamedRef[]
  exceptions: string | null
  notes: string | null
  activatedBy: string | null
  activatedAt: string | null
  applications: number
}

export interface PartnerDetail {
  id: string
  name: string
  kind: PartnerKind
  university: NamedRef | null
  country: string | null
  contact: string | null
  notes: string | null
  versions: AgreementView[]
}

export interface SaveTerms {
  effectiveFrom: string
  effectiveBasis: EffectiveBasis
  endsOn: string | null
  currency: Currency
  base: CommissionBase
  rateKind: RateKind
  rate: number
  rules: AgreementRule[]
  exclusive: boolean
  discounts: AgreementDiscount[]
  conditions: EligibilityCondition[]
  collection: CollectionType
  universityIds: string[]
  exceptions: string | null
  notes: string | null
}

export interface NewPartner {
  kind: PartnerKind
  universityId?: string
  name?: string
  country?: string | null
  contact?: string | null
  notes?: string | null
}

export interface RouteOption {
  agreementId: string
  partnerId: string
  partnerName: string
  kind: PartnerKind
  version: number
  expectedCommission: Money | null
  /** False when none of its rules fits the student: the commission would be entered by hand. */
  fits: boolean
  /** This partner alone brings such a student there: another route needs its reason. */
  exclusive: boolean
}

export interface ApplicationRoute {
  partnerId: string
  partnerName: string
  kind: PartnerKind
  agreementId: string
  version: number
  status: AgreementStatus
  note: string | null
  setAt: string | null
  expectedCommission: Money | null
}
