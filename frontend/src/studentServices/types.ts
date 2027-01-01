import type { Currency, Money } from '../lib/format'
import type { FreeMovement } from '../treasury/types'

export type ServiceKind = 'Visa' | 'Flight' | 'Translation' | 'Residence' | 'Confirmation' | 'StudyService' | 'Other'
export const serviceKinds: ServiceKind[] = ['Visa', 'Flight', 'Translation', 'Residence', 'Confirmation', 'StudyService', 'Other']

export type ServiceStatus = 'Open' | 'InProgress' | 'Done' | 'Cancelled'
export const movableStatuses: ServiceStatus[] = ['Open', 'InProgress', 'Done']

interface Named {
  id: string
  name: string
}

export interface ServiceRow {
  id: string
  student: Named
  enrollmentId: string | null
  university: string | null
  kind: ServiceKind
  status: ServiceStatus
  description: string | null
  assignedTo: Named | null
  dueOn: string | null
  doneOn: string | null
  late: boolean
  currency: Currency
  cost: number
  /** What the student pays; 0 for a free service. */
  price: number
  /** Cost less price: what it takes off the student's profitability. */
  net: number
  obligationId: string | null
  /** Still owed by the student on it. */
  owed: number | null
  note: string | null
  createdAt: string
}

export interface DocumentRow {
  id: string
  studentId: string
  item: string
  receivedOn: string
  heldBy: Named | null
  returnDue: string | null
  returnedOn: string | null
  overdue: boolean
  note: string | null
}

export interface StudentServicesView {
  services: ServiceRow[]
  documents: DocumentRow[]
  cost: Money[]
  charged: Money[]
  net: Money[]
}

export interface ServiceWorklist {
  services: ServiceRow[]
  documents: DocumentRow[]
}

export interface SaveService {
  enrollmentId: string | null
  kind: ServiceKind
  description: string | null
  assignedToId: string | null
  dueOn: string | null
  currency: Currency
  cost: number
  price: number
  note: string | null
}

export interface SaveDocument {
  item: string | null
  receivedOn: string | null
  heldById: string | null
  returnDue: string | null
  note: string | null
}

export interface FundingRow {
  id: string
  installmentId: string
  enrollmentId: string
  installmentNumber: number
  university: string
  currency: Currency
  installmentAmount: number
  studentShare: number
  cashback: number
  advance: number
  /** Still owed to the university once the three parts are counted. */
  universityRemaining: number
  advanceDueOn: string | null
  advanceObligationId: string | null
  /** The payment it went out with. */
  advanceMovementId: string | null
  /** What the student still owes Everest on the advance. */
  advanceOwed: number | null
  advanceLate: boolean
  responsible: Named | null
  guarantors: string | null
  agreement: { id: string; fileName: string } | null
  note: string | null
  /** Whether the user may remove the split: while the advance stands, that cancels a debt, which is the deputy's or the CEO's. */
  canRemove?: boolean
}

export interface CashbackLine {
  enrollmentId: string
  currency: Currency
  approved: number
  used: number
}

export interface StudentFundingView {
  rows: FundingRow[]
  cashback: CashbackLine[]
}

export interface SaveFunding {
  studentShare: number
  cashback: number
  advance: number
  advanceDueOn: string | null
  responsibleId: string | null
  guarantors: string | null
  note: string | null
  /** A new advance only: the safe or account it's paid from, or a payment already entered. */
  locationId: string | null
  movementId: string | null
  usdRate: number | null
  /** With the payment this step posts: who took the money in hand, when it was not the student themself. */
  actualRecipient: string | null
}

/** Where a student's advance can come from: a location, or a payment already entered and not used. */
export interface AdvanceCash {
  locations: Named[]
  payments: FreeMovement[]
}
