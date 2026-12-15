import type { Currency } from '../lib/format'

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
  counterparty: string | null
  actualRecipient: string | null
  description: string | null
  evidenceFileId: string | null
  exceptionReason: string | null
  needsEvidence: boolean
  declineReason: string | null
  reversalOfId: string | null
  reversedById: string | null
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
