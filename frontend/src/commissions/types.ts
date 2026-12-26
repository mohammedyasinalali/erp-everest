import type { ApplicationFileKind } from '../applications/types'
import type { Currency, Money } from '../lib/format'
import type { CollectionType, CommissionBase, EligibilityCondition, NamedRef } from '../partners/types'
import type { FreeMovement } from '../treasury/types'

export type CommissionStatus =
  | 'Expected'
  | 'Conditional'
  | 'Met'
  | 'Confirmed'
  | 'Invoiced'
  | 'PartlyCollected'
  | 'Collected'
  | 'UnderReview'
  | 'Closed'

export const commissionStatuses: CommissionStatus[] = [
  'Expected',
  'Conditional',
  'Met',
  'Confirmed',
  'Invoiced',
  'PartlyCollected',
  'Collected',
  'UnderReview',
  'Closed',
]

/** Before the deputy confirms, amounts and conditions can still change. */
export const beforeConfirmation: CommissionStatus[] = ['Expected', 'Conditional', 'Met']

/** The pill colour for each status. */
export const commissionPill: Record<CommissionStatus, string> = {
  Expected: 'muted',
  Conditional: 'warn',
  Met: 'info',
  Confirmed: 'info',
  Invoiced: 'info',
  PartlyCollected: 'warn',
  Collected: 'ok',
  UnderReview: 'rejected',
  Closed: 'muted',
}

export type ClaimReason = 'PartnerRejected' | 'PartnerDisputed' | 'ApplicationClosed'
export type ClaimDecision = 'Restored' | 'LossApproved'

export interface CommissionRow {
  id: string
  applicationId: string
  applicationCode: string
  student: NamedRef
  university: string
  partner: string
  version: number
  status: CommissionStatus
  entitlement: Money
  collected: Money
  outstanding: Money
  expectedOn: string | null
  reducedOn: string | null
}

export interface CommissionTotal {
  status: CommissionStatus
  currency: Currency
  count: number
  amount: number
}

export interface CommissionsPage {
  items: CommissionRow[]
  hasMore: boolean
  totals: CommissionTotal[]
}

export interface CollectionRow {
  id: string
  kind: CollectionType
  amount: number
  receivedOn: string
  note: string | null
  recordedBy: string | null
  recordedAt: string
  /** The treasury receipt the cash came in with. */
  movementId: string | null
  /** Taken back with its receipt: kept, not counted. */
  reversedAt: string | null
}

/** Where cash collected in a currency can go: a location, or a receipt already in the treasury. */
export interface CollectionCash {
  locations: NamedRef[]
  receipts: FreeMovement[]
}

/** What proves one of the agreement's conditions, and its date. Neither file nor reference on those ticked before proofs were kept. */
export interface EvidenceRow {
  condition: EligibilityCondition
  provenOn: string
  reference: string | null
  file: { fileId: string; name: string } | null
  recordedBy: string | null
  recordedAt: string
}

/** A paper already on the application. */
export interface ApplicationPaper {
  fileId: string
  kind: ApplicationFileKind
  name: string
}

export interface ClaimRow {
  id: string
  reason: ClaimReason
  details: string
  statusBefore: CommissionStatus
  openedBy: string | null
  openedAt: string
  decision: ClaimDecision | null
  approvedLoss: number | null
  /** What the agent gives back of the loss, and how much came in. */
  recovery: { amount: number; recovered: number; obligationId: string | null; cancelled: boolean } | null
  decisionNote: string | null
  decidedBy: string | null
  decidedAt: string | null
  files: { fileId: string; name: string; addedBy: string | null; addedAt: string }[]
}

/** The log of every claim, for those who decide them. */
export interface ClaimLog {
  items: { commissionId: string; applicationCode: string; student: NamedRef; partner: string; currency: Currency; claim: ClaimRow }[]
  hasMore: boolean
  open: number
  totals: { currency: Currency; losses: number; toRecover: number; recovered: number }[]
}

export interface CommissionDetail {
  id: string
  applicationId: string
  applicationCode: string
  applicationStage: string
  student: NamedRef
  university: string
  fee: Money
  partnerId: string
  partner: string
  agreementId: string
  version: number
  status: CommissionStatus
  currency: Currency
  calculated: number | null
  gross: number
  tax: number
  bonus: number
  total: number
  exceptionReason: string | null
  enteredBy: string | null
  enteredAt: string | null
  expectedOn: string | null
  required: EligibilityCondition[]
  evidence: EvidenceRow[]
  applicationPapers: ApplicationPaper[]
  confirmedAmount: number | null
  confirmNote: string | null
  confirmedBy: string | null
  confirmedAt: string | null
  invoiceNumber: string | null
  invoicedOn: string | null
  entitlement: number
  collectedTotal: number
  collectedByKind: { kind: CollectionType; amount: number }[]
  losses: number
  outstanding: number
  reducedFrom: number | null
  reducedOn: string | null
  collections: CollectionRow[]
  claims: ClaimRow[]
  canReview: boolean
  base: CommissionBase
  /** The student paid more since it was confirmed: the agreement now gives `calculated`. */
  needsReconfirmation: boolean
  /** None of the agreement's rules fits the student: nothing is worked out by itself. */
  noRule: boolean
  /** Who a loss could be recovered from. */
  agent: string | null
}

/** Everest's commission as it shows on the application. */
export interface ApplicationCommission {
  id: string
  status: CommissionStatus
  entitlement: Money
  outstanding: Money
}

export interface SaveAmounts {
  gross: number
  tax: number
  bonus: number
  expectedOn: string | null
  reason: string | null
}
