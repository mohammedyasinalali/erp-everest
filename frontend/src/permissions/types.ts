import type { Permission, Position } from '../auth/types'
import type { NamedRef } from '../students/types'

/** A permission a manager gave an employee on top of their position's. */
export interface ExtraPermissionRow {
  id: string
  user: NamedRef
  position: Position | null
  permission: Permission
  grantedBy: NamedRef
  grantedAt: string
}

/** Someone who can be given permissions, and what they may do already. */
export interface GrantCandidate {
  id: string
  name: string
  position: Position | null
  holds: Permission[]
}

export interface GrantOptions {
  /** What the user can give, each with the one it doesn't work without. */
  permissions: { permission: Permission; needs: Permission | null }[]
  people: GrantCandidate[]
}

export const permissionAreas = ['students', 'agents', 'partners', 'sales', 'money', 'management'] as const

const areaOf: Record<string, (typeof permissionAreas)[number]> = {
  students: 'students',
  admissions: 'students',
  applications: 'students',
  enrollments: 'students',
  services: 'students',
  funding: 'students',
  agents: 'agents',
  programs: 'partners',
  agreements: 'partners',
  commissions: 'partners',
  payouts: 'partners',
  leads: 'sales',
  offers: 'sales',
  grants: 'sales',
  treasury: 'money',
  payroll: 'money',
}

/** The section a permission is listed under. */
export const permissionArea = (permission: Permission) => areaOf[permission.split('.')[0]] ?? 'management'
