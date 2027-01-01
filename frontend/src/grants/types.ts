import type { Currency } from '../lib/format'

export const grantSources = ['Target', 'CommissionInKind', 'Bonus', 'Free', 'Purchased'] as const
export type GrantSource = (typeof grantSources)[number]
/** What can be entered by hand: a commission paid in grants comes in with its collection. */
export const enteredSources = ['Target', 'Bonus', 'Free', 'Purchased'] as const satisfies readonly GrantSource[]

export const grantStatuses = ['InStock', 'Sold', 'Replaced', 'Withdrawn'] as const
export type GrantStatus = (typeof grantStatuses)[number]

export const saleKinds = ['Paid', 'Deferred', 'Offset'] as const
export type GrantSaleKind = (typeof saleKinds)[number]

export const buyers = ['Agent', 'Student', 'Other'] as const
export type GrantBuyer = (typeof buyers)[number]

export const issuances = ['NotIssued', 'Issued', 'Refused'] as const
export type GrantIssuance = (typeof issuances)[number]

export const cancellations = ['NotAdmitted', 'StudentWithdrew', 'Mistake'] as const
export type GrantSaleCancellation = (typeof cancellations)[number]

export const withdrawals = ['Expired', 'ReturnedToSource', 'WrittenOff'] as const
export type WithdrawalReason = (typeof withdrawals)[number]

export interface GrantSaleRow {
  id: string
  grantId: string
  kind: GrantSaleKind
  buyer: GrantBuyer
  buyerId: string | null
  buyerName: string
  seller: string
  price: number
  capital: number
  directCosts: number
  result: number
  currency: Currency
  soldOn: string
  documentRef: string | null
  applicationCode: string | null
  student: string | null
  issuance: GrantIssuance
  deliveredOn: string | null
  lossApproved: boolean
  status: 'Active' | 'Cancelled'
  cancelledFor: GrantSaleCancellation | null
  cancelledOn: string | null
  cancelReason: string | null
  /** Cancelled: what goes back to the buyer of what the sale brought in, owed in the treasury. */
  refund: number | null
  obligationId: string | null
  owed: number | null
  /** What the sale brought in, as cash or as another party paid for the company. Empty for a buyer the reader doesn't see. */
  received: number | null
  /** Cancelled: what the company kept of that, which is in the grant result. */
  kept: number | null
}

export interface GrantRow {
  id: string
  number: number
  source: GrantSource
  status: GrantStatus
  universityId: string
  university: string
  partnerId: string | null
  partner: string | null
  currency: Currency
  nominalValue: number
  cashCost: number
  valuation: number | null
  marketPrice: number | null
  marketPriceOn: string | null
  expectedDifference: number | null
  lossFloor: number | null
  receivedOn: string
  validUntil: string | null
  ageDays: number
  expiresSoon: boolean
  expired: boolean
  faculties: string | null
  language: string | null
  replacesNumber: number | null
  replacedByNumber: number | null
  sale: GrantSaleRow | null
}

export type GrantAttemptOutcome = 'Waiting' | 'Accepted' | 'Refused' | 'Dropped'

/** One attempt to use a sold grant for a student. The student is empty for who doesn't see them. */
export interface GrantAttempt {
  id: string
  on: string
  applicationCode: string | null
  student: string | null
  outcome: GrantAttemptOutcome
  answeredOn: string | null
  note: string | null
  recordedBy: string | null
}

export interface GrantAgreement {
  id: string
  version: number
  effectiveFrom: string
  endsOn: string | null
}

/** Who a grant could have come from, with the agreements that cover its university. */
export interface GrantOrigin {
  id: string
  name: string
  agreements: GrantAgreement[]
}

export interface GrantDetail {
  grant: GrantRow
  agreement: GrantAgreement | null
  allowedAttempts: number | null
  attemptsUsed: number
  attempts: GrantAttempt[]
  sourceReference: string | null
  exceptions: string | null
  note: string | null
  valuedBy: string | null
  valuedAt: string | null
  lossApprovedBy: string | null
  lossNote: string | null
  swapDifference: number | null
  replacesId: string | null
  replacedById: string | null
  withdrawnFor: WithdrawalReason | null
  withdrawnOn: string | null
  commissionCollectionId: string | null
  sales: GrantSaleRow[]
  /** Its reference in the old records: a grant of the opening stock comes in with it, once. */
  legacyRef: string | null
}

export interface GrantStockTotal {
  currency: Currency
  count: number
  capital: number
  nominal: number
  market: number | null
  expectedDifference: number
}

export interface GrantsView {
  rows: GrantRow[]
  stock: GrantStockTotal[]
  /** The day the books opened, for whoever enters grants. Null while no safe or account is open. */
  booksOpenedOn?: string | null
}

export interface GrantReceiptOption {
  id: string
  on: string
  amount: number
  free: number
  currency: Currency
  party: string | null
  note: string | null
}

export interface GrantOffsetOption {
  id: string
  openedOn: string
  balance: number
  currency: Currency
  reason: string
}

export interface GrantResultLine {
  key: string
  currency: Currency
  sales: number
  revenue: number
  capital: number
  directCosts: number
  result: number
  withdrawn: number
  withdrawnLoss: number
  /** Sales cancelled in that time that left the company something of what they brought in. */
  cancelled: number
  kept: number
  net: number
}

export interface GrantAgeLine {
  currency: Currency
  bucket: string
  count: number
  capital: number
}

export interface GrantResultsView {
  from: string
  to: string
  bySource: GrantResultLine[]
  byUniversity: GrantResultLine[]
  byMonth: GrantResultLine[]
  total: GrantResultLine[]
  stock: GrantStockTotal[]
  ages: GrantAgeLine[]
  expiringSoon: GrantRow[]
}

export interface SellGrant {
  kind: GrantSaleKind
  buyer: GrantBuyer
  buyerId: string | null
  buyerName: string | null
  price: number
  soldOn: string | null
  documentRef: string | null
  directCosts: number
  application: string | null
  movementId: string | null
  offsetObligationId: string | null
  dueOn: string | null
  note: string | null
}

export interface SaveGrant {
  source: GrantSource
  universityId: string
  currency: Currency
  nominalValue: number
  receivedOn: string | null
  partnerId: string | null
  agreementId: string | null
  sourceReference: string | null
  cashCost: number
  validUntil: string | null
  faculties: string | null
  exceptions: string | null
  language: string | null
  note: string | null
  sale: SellGrant | null
  allowedAttempts: number | null
  legacyRef: string | null
}

export interface GrantTerms {
  partnerId: string | null
  agreementId: string | null
  allowedAttempts: number | null
  faculties: string | null
  exceptions: string | null
  language: string | null
  validUntil: string | null
  sourceReference: string | null
  note: string | null
}

/** Green for a gain, red for a loss, plain at zero. */
export const resultTone = (value: number) => (value > 0 ? 'pos' : value < 0 ? 'neg' : '')
