import type { Permission } from '../auth/types'
import type { NamedRef } from '../students/types'

export type DelegationStatus = 'Pending' | 'Approved' | 'Rejected' | 'Revoked'

/** A manager lends part of their permissions to an employee for a set time (R11-03). */
export interface DelegationRow {
  id: string
  code: string
  delegator: NamedRef
  delegate: NamedRef
  permissions: Permission[]
  reason: string
  startsAt: string
  endsAt: string
  status: DelegationStatus
  inForce: boolean
  expired: boolean
  requestedAt: string
  decidedBy: NamedRef | null
  decidedAt: string | null
  decisionNote: string | null
  revokedBy: NamedRef | null
  revokedAt: string | null
  canDecide: boolean
  canRevoke: boolean
}

export interface DelegationOptions {
  canRequest: boolean
  canApprove: boolean
  delegable: Permission[]
  maxDays: number
}
