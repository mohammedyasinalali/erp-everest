import type { Currency, Money } from '../lib/format'

export type LocationKind = 'Safe' | 'Custody' | 'Bank' | 'ThirdParty'
export const locationKinds: LocationKind[] = ['Safe', 'Custody', 'Bank', 'ThirdParty']

export type MovementKind = 'Receipt' | 'Payment' | 'Transfer' | 'Exchange' | 'PersonalFunding' | 'Reversal'
/** What finance enters; personal funding is the holder's own, and a reversal comes from the movement it undoes. */
export const enteredKinds: MovementKind[] = ['Receipt', 'Payment', 'Transfer', 'Exchange']

export type MovementStatus = 'InTransit' | 'AwaitingApproval' | 'Posted' | 'Cancelled'
export type CountStatus = 'Matched' | 'Open' | 'Resolved'

export interface CountSummary {
  id: string
  countedOn: string
  expected: number
  counted: number
  difference: number
  status: CountStatus
}

export interface LocationRow {
  id: string
  name: string
  kind: LocationKind
  currency: Currency
  holderId: string
  holder: string
  openingBalance: number
  openedOn: string
  legacyRef: string | null
  closedOn: string | null
  balance: number
  incoming: number
  sending: number
  lastCount: CountSummary | null
  countedToday: boolean
}

export interface MovementRow {
  id: string
  kind: MovementKind
  status: MovementStatus
  fromId: string | null
  from: string | null
  toId: string | null
  to: string | null
  amount: number
  currency: Currency
  toAmount: number | null
  toCurrency: Currency | null
  usdRate: number
  usdEquivalent: number
  operationOn: string
  recordedAt: string
  recordedBy: string | null
  /** Who recorded it: they may refuse it in transit, and may not approve their own funding. */
  recordedById: string
  counterparty: string | null
  actualRecipient: string | null
  description: string | null
  evidenceFileId: string | null
  exceptionReason: string | null
  needsEvidence: boolean
  declineReason: string | null
  reversalOfId: string | null
  reversedById: string | null
  costCentreId?: string | null
  spendingClass?: SpendingClass | null
  enrollmentId?: string | null
  /** What is left of it not set against anything. Given only for a payment that no longer says what it is for. */
  free?: number | null
}

export interface CountRow {
  id: string
  locationId: string
  location: string
  currency: Currency
  countedOn: string
  countedAt: string
  by: string | null
  expected: number
  counted: number
  difference: number
  status: CountStatus
  resolution: string | null
}

export interface LiquidityLine {
  currency: Currency
  available: number
  inTransit: number
  heldForOthers: number
  monthlySpending: number | null
  months: number | null
  warning: boolean
  /** The monthly spending is this month's approved budgets (R08-02), not the figure entered by hand. */
  spendingFromBudgets?: boolean
}

export interface SpendingView {
  version: number
  monthly: Partial<Record<Currency, number>>
  setBy: string | null
  setAt: string
}

export interface TreasuryOverview {
  today: string
  closedThrough: string | null
  liquidity: LiquidityLine[]
  locations: LocationRow[]
  waiting: MovementRow[]
  needsEvidence: MovementRow[]
  openDifferences: CountRow[]
  flowsFrom: string
  flows: { currency: Currency; in: number; out: number }[]
  spending: SpendingView | null
  obligations: ObligationTotal[]
  /** The day the books opened: what is dated before it is an opening balance. Null while no safe or account is open. */
  booksOpenedOn?: string | null
  /** Payments that went out and no longer say what they are for: the advance they opened was cancelled, or what they paid was taken back. */
  freePayments?: MovementRow[]
}

export interface LocationView {
  location: LocationRow
  movements: MovementRow[]
  counts: CountRow[]
  today: string
  closedThrough: string | null
}

export interface MineView {
  locations: LocationRow[]
  incoming: MovementRow[]
}

export interface HolderOption {
  id: string
  name: string
}

export interface SaveLocation {
  name: string
  kind: LocationKind
  currency: Currency
  holderId: string
  openingBalance: number
  openedOn: string
  legacyRef: string | null
}

/** What a movement does to one location: money in is positive, out negative, nothing if it never touched it. */
export function effectOn(m: MovementRow, locationId: string): number {
  if (m.status === 'Cancelled' || m.status === 'AwaitingApproval') return 0
  if (m.fromId === locationId) return -m.amount
  if (m.toId === locationId && m.status === 'Posted') return m.toAmount ?? m.amount
  return 0
}

// ── Obligations, advances and allocations (R07-03, R07-04) ─────────────────

export type ObligationKind = 'Debt' | 'Advance'
export const obligationKinds: ObligationKind[] = ['Debt', 'Advance']
export type ObligationDirection = 'OwedToUs' | 'OwedByUs'
export const directions: ObligationDirection[] = ['OwedToUs', 'OwedByUs']
export type PartyKind = 'Agent' | 'Partner' | 'Student' | 'Employee' | 'Other'
export const partyKinds: PartyKind[] = ['Agent', 'Partner', 'Student', 'Employee', 'Other']
/**
 * Who can be made to owe the company: an advance, or a debt entered by hand. An agent only by whoever approves payouts,
 * since what an agent owes is set against their commission (R05-01).
 */
export const owingKinds = (approvesPayouts: boolean): PartyKind[] => (approvesPayouts ? partyKinds : partyKinds.filter((k) => k !== 'Agent'))
export type ObligationStatus = 'Open' | 'Settled' | 'Cancelled'
export type AllocationKind = 'Cash' | 'Offset' | 'Settlement'

export interface ObligationRow {
  id: string
  kind: ObligationKind
  direction: ObligationDirection
  partyKind: PartyKind
  partyId: string | null
  partyName: string
  amount: number
  currency: Currency
  settled: number
  balance: number
  status: ObligationStatus
  openedOn: string
  dueOn: string | null
  daysOverdue: number | null
  reason: string
  legacyRef: string | null
  originMovementId: string | null
  originKind: MovementKind | null
  createdBy: string | null
  cancelReason: string | null
  costCentreId?: string | null
  spendingClass?: SpendingClass | null
  enrollmentId?: string | null
  /** An agent's commission: paid from the agent's page once the CEO approves the payout. */
  isCommission?: boolean
  /** What a payslip or its adjustment owes: corrected in payroll, never cancelled here. */
  isPayroll?: boolean
  payslipId?: string | null
}

export interface AllocationRow {
  id: string
  kind: AllocationKind
  movementId: string | null
  movementKind: MovementKind | null
  movementLocation: string | null
  otherId: string | null
  otherParty: string | null
  amount: number
  currency: Currency
  on: string
  by: string | null
  at: string
  note: string | null
  authorizationFileId: string | null
  reversedAt: string | null
  reverseReason: string | null
}

export interface CashSource {
  id: string
  kind: MovementKind
  operationOn: string
  location: string | null
  counterparty: string | null
  amount: number
  left: number
}

export interface ObligationView {
  obligation: ObligationRow
  allocations: AllocationRow[]
  cashSources: CashSource[]
  counterparts: ObligationRow[]
  today: string
  closedThrough: string | null
  /** The viewer sees the page of the agent it's with. */
  canOpenAgent?: boolean
  /** Something open with the same party isn't offered to this viewer: a commission against an advance or a debt is the CEO's. */
  commissionsWithheld?: boolean
}

export interface ObligationTotal {
  direction: ObligationDirection
  kind: ObligationKind
  currency: Currency
  balance: number
  count: number
  overdue: number
}

export interface ObligationsView {
  totals: ObligationTotal[]
  items: ObligationRow[]
}

/** A posted movement with money not yet set against anything. */
export interface FreeMovement {
  id: string
  operationOn: string
  amount: number
  free: number
  currency: Currency
  counterparty: string | null
  description: string | null
}

/** Where cash goes in or out: a location, or a movement already entered. The rate is for a location not in dollars. */
export interface CashSourceValue {
  locationId: string
  movementId: string
  rate: string
}
export const noCashSource: CashSourceValue = { locationId: '', movementId: '', rate: '' }

/** An amount as typed, where zero counts too: an opening balance, counted cash. */
export const zeroOrMore = (text: string) => /^(\d+(\.\d{1,2})?|\.\d{1,2})$/.test(text.trim())

/** Who a debt or an advance is with, as a form edits it. */
export interface Party {
  kind: PartyKind
  id: string
  name: string
}

export interface PartyOption {
  id: string
  name: string
}

export interface SaveObligation {
  kind: ObligationKind
  direction: ObligationDirection
  partyKind: PartyKind
  partyId: string | null
  partyName: string | null
  amount: number
  currency: Currency
  openedOn: string
  dueOn: string | null
  reason: string
  legacyRef: string | null
  originMovementId: string | null
  costCentreId?: string | null
  spendingClass?: SpendingClass | null
  registration?: string | null
}

/** The same agent, partner, student or employee, or the same outside name: setting them against each other is an offset. */
export function sameParty(a: ObligationRow, b: ObligationRow) {
  return a.partyKind === b.partyKind && (a.partyId !== null ? a.partyId === b.partyId : a.partyName.toLowerCase() === b.partyName.toLowerCase())
}

// ── Budgets and cost centres (R08-02) ─────────────────────────────────────

export type SpendingClass = 'Fixed' | 'Variable' | 'Seasonal' | 'Exceptional'
export const spendingClasses: SpendingClass[] = ['Fixed', 'Variable', 'Seasonal', 'Exceptional']
export type AllocationBase = 'NotAllocated' | 'AllRegistrations' | 'AgentRegistrations' | 'DirectRegistrations'
export const allocationBases: AllocationBase[] = ['NotAllocated', 'AllRegistrations', 'AgentRegistrations', 'DirectRegistrations']
export type Department = 'Management' | 'Agents' | 'Admissions' | 'Documents' | 'HumanResources' | 'Finance' | 'Sales' | 'Marketing' | 'IT'
export type OverrunStatus = 'Pending' | 'Approved' | 'Rejected'

/** What spending is booked to: a cost centre, its class, and the application code when it's a service for one student. */
export interface Booking {
  costCentreId: string
  spendingClass: SpendingClass | ''
  registration: string
}

export interface CostCentreRow {
  id: string
  code: string
  name: string
  department: Department | null
  allocationBase: AllocationBase
  isActive: boolean
  isGeneral: boolean
}

export interface PendingBudget {
  id: string
  amount: number
  note: string | null
  by: string | null
  at: string
  /** The reader may decide on it: not on what they asked for themselves. */
  canDecide: boolean
}

export interface BudgetRow {
  costCentreId: string
  code: string
  name: string
  department: Department | null
  currency: Currency
  budgetId: string | null
  budget: number | null
  approvedBy: string | null
  overruns: number
  spent: number
  committed: number
  limit: number | null
  remaining: number | null
  consumption: number | null
  over: boolean
  unbudgeted: boolean
  byClass: Partial<Record<SpendingClass, number>>
  pending: PendingBudget | null
}

export interface OverrunRow {
  id: string
  costCentreId: string
  costCentre: string
  month: string
  currency: Currency
  amount: number
  reason: string
  status: OverrunStatus
  requestedBy: string | null
  requestedAt: string
  decidedBy: string | null
  decidedAt: string | null
  decisionNote: string | null
  canDecide: boolean
}

export interface BudgetMonthView {
  month: string
  today: string
  rows: BudgetRow[]
  overruns: OverrunRow[]
  costCentres: CostCentreRow[]
}

export interface CentreAllocation {
  costCentreId: string
  code: string
  name: string
  isGeneral: boolean
  allocationBase: AllocationBase
  total: number
  direct: number
  spread: number
  unallocated: number
  registrations: number
}

export interface RegistrationCost {
  enrollmentId: string
  application: string | null
  student: string
  university: string
  enrolledOn: string
  viaAgent: boolean
  direct: number
  departments: number
  general: number
  total: number
}

export interface AllocationView {
  from: string
  to: string
  currency: Currency
  total: number
  direct: number
  spread: number
  unallocated: number
  balanced: boolean
  centres: CentreAllocation[]
  registrations: RegistrationCost[]
}

/** How much of a budget is used, as a tone: under 80% fine, up to 100% careful, past it over. */
export function consumptionTone(row: Pick<BudgetRow, 'consumption' | 'over' | 'unbudgeted'>): 'ok' | 'warn' | 'bad' | 'muted' {
  if (row.over) return 'bad'
  if (row.unbudgeted) return 'warn'
  if (row.consumption === null) return 'muted'
  if (row.consumption > 100) return 'bad'
  return row.consumption >= 80 ? 'warn' : 'ok'
}

export type FounderEntryKind = 'Capital' | 'Loan' | 'Salary' | 'Commission' | 'Distribution' | 'Drawing'
export const founderEntryKinds: FounderEntryKind[] = ['Capital', 'Loan', 'Drawing', 'Salary', 'Commission', 'Distribution']

/** Capital and loans go both ways; a drawing only out; the rest is credited without cash. */
export const founderCash = (kind: FounderEntryKind) => ['Capital', 'Loan', 'Drawing'].includes(kind)

/** The founder's balances in one currency. Capital is the company's own; the loans and the running account are owed. */
export interface FounderAccountLine {
  currency: Currency
  capital: number
  loans: number
  current: number
  netAssets: number
  afterFounder: number
}

/** Whether the founder has anything in this currency. */
export const founderHas = (l: FounderAccountLine) => l.capital !== 0 || l.loans !== 0 || l.current !== 0

export interface FounderEntry {
  id: string
  kind: FounderEntryKind
  out: boolean
  balance: 'Capital' | 'Loans' | 'Current'
  amount: number
  currency: Currency
  on: string
  legacyRef: string | null
  movementId: string | null
  locationId: string | null
  location: string | null
  note: string | null
  undone: boolean
  undoneReason: string | null
  running: number | null
}

export interface FounderView {
  today: string
  lines: FounderAccountLine[]
  entries: FounderEntry[]
}

export type AssetKind = 'Furniture' | 'Device' | 'Vehicle' | 'Property' | 'Software' | 'Deposit' | 'Other'
export const assetKinds: AssetKind[] = ['Furniture', 'Device', 'Vehicle', 'Property', 'Software', 'Deposit', 'Other']

export interface AssetRow {
  id: string
  kind: AssetKind
  name: string
  place: string | null
  responsibleId: string | null
  responsible: string | null
  purchasedOn: string
  cost: number
  value: number
  currency: Currency
  legacyRef: string | null
  note: string | null
  removedOn: string | null
  removeReason: string | null
}

export interface AssetsView {
  today: string
  totals: Money[]
  items: AssetRow[]
  people: HolderOption[]
}

export interface SaveAsset {
  kind: AssetKind
  name: string
  place: string | null
  responsibleId: string | null
  value: number
  note: string | null
  purchasedOn?: string
  cost?: number
  currency?: Currency
  legacyRef?: string | null
}
