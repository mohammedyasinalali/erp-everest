import type { Permission, Position } from '../auth/types'
import type { Department } from '../employees/types'
import type { NamedRef } from '../students/types'

export type AssetKind = 'Device' | 'Account' | 'Key' | 'Other'
export const assetKinds: AssetKind[] = ['Device', 'Account', 'Key', 'Other']

/** Something of the company an employee holds, or held (R09-04). */
export interface AssetRow {
  id: string
  employeeId: string
  kind: AssetKind
  name: string
  identifier: string | null
  givenOn: string
  note: string | null
  isHeld: boolean
  returnedOn: string | null
  returnNote: string | null
  returnedTo: NamedRef | null
}

export interface SaveAsset {
  kind: AssetKind
  name: string
  identifier: string | null
  givenOn?: string
  note: string | null
}

export type DepartureStatus = 'Open' | 'Completed' | 'Cancelled'
export type DepartureDecision = 'Pending' | 'Stop' | 'Handover'
export type DepartureBlocker = 'decision_pending' | 'assets_held' | 'tasks_open' | 'cash_held'

export interface DepartureRow {
  id: string
  employee: NamedRef
  department: Department
  lastDay: string
  status: DepartureStatus
  decision: DepartureDecision
  handoverUntil: string | null
  accessBlocked: boolean
  openedAt: string
  closedAt: string | null
}

export interface DepartureTask {
  id: string
  title: string
  department: Department
  dueOn: string | null
  priority: string
}

/** An employee's departure file: the decision on the account, what they hold and what stops it from closing. */
export interface DepartureFile {
  id: string
  employee: NamedRef
  jobTitle: string
  department: Department
  userId: string | null
  position: Position | null
  lastDay: string
  reason: string | null
  openedBy: NamedRef
  openedAt: string
  status: DepartureStatus
  decision: DepartureDecision
  decidedBy: NamedRef | null
  decidedAt: string | null
  decisionNote: string | null
  handoverUntil: string | null
  handoverPermissions: Permission[]
  inHandover: boolean
  accessBlocked: boolean
  handoverOptions: Permission[]
  maxHandoverDays: number
  assets: AssetRow[]
  openTasks: DepartureTask[]
  cashHeld: { id: string; name: string; currency: string }[]
  blockers: DepartureBlocker[]
  closedBy: NamedRef | null
  closedAt: string | null
  settlementNote: string | null
  canDecide: boolean
}

/** The state a person reads on a file: where the account stands. */
export function departureState(d: { status: DepartureStatus; decision: DepartureDecision; accessBlocked: boolean }): string {
  if (d.status !== 'Open') return d.status
  if (d.decision === 'Pending') return 'Pending'
  if (d.decision === 'Handover') return d.accessBlocked ? 'HandoverOver' : 'Handover'
  return 'Stopped'
}

export function departurePill(d: { status: DepartureStatus; decision: DepartureDecision; accessBlocked: boolean }): string {
  const state = departureState(d)
  return state === 'Pending' || state === 'Handover' ? 'warn' : state === 'Completed' || state === 'Cancelled' ? 'muted' : 'rejected'
}
