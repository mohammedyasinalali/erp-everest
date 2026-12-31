import type { Department } from '../employees/types'
import type { Currency } from '../lib/format'

export type PayApproval = 'Pending' | 'Approved' | 'Rejected'
export type PayItemKind = 'Overtime' | 'Incentive' | 'Deduction' | 'Share'
export type PayLineKind = 'Salary' | 'Overtime' | 'Incentive' | 'Deduction' | 'Drawing' | 'Share'
export type PayProblem = 'no_contract' | 'currency'
/** The last two: something in the month still waits for the CEO, and a closed month takes no more approvals. */
export type CannotClose = 'not_ended' | 'previous_open' | 'later_closed' | 'contract_pending' | 'items_pending'

/** Who the contracts belong to: enough for the payroll page, without the HR file. */
export interface PayrollEmployee {
  id: string
  fullName: string
  jobTitle: string
  department: Department
  hiredOn: string
}

export interface ContractRow {
  id: string
  effectiveFrom: string
  monthlyAmount: number
  currency: Currency
  payDelayDays: number
  note: string | null
  approval: PayApproval
  createdBy: string | null
  decidedBy: string | null
  decidedAt: string | null
  decisionNote: string | null
  /** It waits, and the reader may decide: not on what they entered or on their own pay. */
  canDecide: boolean
  /** Paid with the salary, and taken off the share when it's worked out. */
  monthlyDrawing: number
  sharePercent: number | null
  shareBasis: string | null
  /** The least the share comes to. */
  guarantee: number | null
}

/** How a share was worked out from the contract. */
export interface ShareCalculation {
  from: string
  to: string
  profit: number
  percent: number
  share: number
  guarantee: number | null
  drawn: number
}

export interface ItemRow {
  id: string
  employeeId: string
  employee: string
  month: string
  kind: PayItemKind
  amount: number
  currency: Currency
  note: string
  approval: PayApproval
  disputed: boolean
  disputeNote: string | null
  createdBy: string | null
  decisionNote: string | null
  payslipId: string | null
  canDecide: boolean
  calculation: ShareCalculation | null
  /** Approved and then contested, and the reader may end the dispute against it. */
  canRefuse: boolean
}

export interface AdjustmentRow {
  id: string
  payslipId: string
  employee: string
  month: string
  amount: number
  currency: Currency
  reason: string
  approval: PayApproval
  createdBy: string | null
  decisionNote: string | null
  obligationId: string | null
  settled: number | null
  canDecide: boolean
}

export interface PayRow {
  employeeId: string
  employee: string
  department: Department
  currency: Currency | null
  daysInMonth: number
  paidDays: number
  gross: number
  deductions: number
  net: number
  payslipId: string | null
  dueOn: string | null
  paid: number | null
  problem: PayProblem | null
  /** A contract version that would pay days of this month still waits for approval. */
  contractWaiting: boolean
}

export interface MonthView {
  month: string
  today: string
  closed: boolean
  closedAt: string | null
  closedBy: string | null
  cannotClose: CannotClose | null
  lastClosed: string | null
  rows: PayRow[]
  items: ItemRow[]
}

export interface PayLine {
  kind: PayLineKind
  amount: number
  days: number | null
  from: string | null
  to: string | null
  monthlyAmount: number | null
  itemId: string | null
  note: string | null
}

export interface PayslipView {
  id: string
  employeeId: string
  employee: string
  jobTitle: string
  department: Department
  month: string
  currency: Currency
  daysInMonth: number
  paidDays: number
  lines: PayLine[]
  gross: number
  deductions: number
  net: number
  dueOn: string
  paid: number
  left: number
  adjustments: AdjustmentRow[]
}

export interface PayslipSummary {
  id: string
  month: string
  currency: Currency
  net: number
  dueOn: string
  paid: number
}

export interface PendingContract {
  employeeId: string
  employee: string
  contract: ContractRow
}

export interface ApprovalsView {
  contracts: PendingContract[]
  items: ItemRow[]
  adjustments: AdjustmentRow[]
}

export interface SaveContract {
  effectiveFrom: string
  monthlyAmount: number
  currency: Currency
  payDelayDays: number
  note: string | null
  monthlyDrawing: number
  sharePercent: number | null
  shareBasis: string | null
  guarantee: number | null
}

export interface SaveItem {
  employeeId: string
  month: string
  kind: PayItemKind
  amount: number
  note: string
  /** For a share: the amount is worked out from it. */
  profit?: number
  shareFrom?: string
  shareTo?: string
}

/** "2026-10-01" → "2026-10". */
export const monthKey = (iso: string) => iso.slice(0, 7)

/** The month before the one a day falls in, as "yyyy-MM": the one usually being closed. */
export function previousMonth(today: string): string {
  const [y, m] = today.split('-').map(Number)
  return m === 1 ? `${y - 1}-12` : `${y}-${String(m - 1).padStart(2, '0')}`
}
