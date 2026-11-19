import type { Money } from '../lib/format'

export type Department =
  | 'Management'
  | 'Agents'
  | 'Admissions'
  | 'Documents'
  | 'HumanResources'
  | 'Finance'
  | 'Sales'
  | 'Marketing'
  | 'IT'

export const departments: Department[] = [
  'Management',
  'Agents',
  'Admissions',
  'Documents',
  'HumanResources',
  'Finance',
  'Sales',
  'Marketing',
  'IT',
]

export type EmployeeStatus = 'Active' | 'Left'
export type LeaveType = 'Annual' | 'Sick' | 'Unpaid' | 'Other'
export const leaveTypes: LeaveType[] = ['Annual', 'Sick', 'Unpaid', 'Other']
export type LeaveStatus = 'Pending' | 'Approved' | 'Rejected' | 'Cancelled'

export interface AwayInfo {
  type: LeaveType
  until: string
}

export interface EmployeesSummary {
  activeEmployees: number
  awayToday: number
  pendingRequests: number
  leftEmployees: number
}

export interface EmployeeListItem {
  id: string
  fullName: string
  jobTitle: string
  department: Department
  phone: string
  status: EmployeeStatus
  awayToday: AwayInfo | null
  annualLeaveRemaining: number
  pendingRequests: number
  hasLogin: boolean
}

export interface LeaveBalance {
  year: number
  allowance: number
  taken: number
  pending: number
  remaining: number
}

export interface LeaveRow {
  id: string
  type: LeaveType
  startsOn: string
  endsOn: string
  workingDays: number
  reason: string | null
  status: LeaveStatus
  requestedAt: string
  reviewedAt: string | null
  reviewedBy: string | null
  reviewNote: string | null
}

export interface EmployeeProfile {
  id: string
  fullName: string
  jobTitle: string
  department: Department
  phone: string
  email: string | null
  hiredOn: string
  annualLeaveDays: number
  status: EmployeeStatus
  leftOn: string | null
  notes: string | null
  monthlySalary: Money | null
  userId: string | null
  loginEmail: string | null
  awayToday: AwayInfo | null
  balance: LeaveBalance
  leave: LeaveRow[]
}

export interface PendingLeave {
  id: string
  employeeId: string
  employeeName: string
  department: Department
  type: LeaveType
  startsOn: string
  endsOn: string
  workingDays: number
  reason: string | null
  requestedAt: string
  annualLeaveRemaining: number
}

export interface SaveEmployee {
  fullName: string
  jobTitle: string
  department: Department
  phone: string
  email: string | null
  hiredOn: string
  annualLeaveDays: number
  notes: string | null
  userId: string | null
  monthlySalary: Money | null
}

export interface LeaveInput {
  type: LeaveType
  startsOn: string
  endsOn: string
  reason: string | null
}

export interface AvailableUser {
  id: string
  fullName: string
  email: string
  role: string
}

export interface MyLeave {
  employeeId: string
  fullName: string
  jobTitle: string
  department: Department
  balance: LeaveBalance
  requests: LeaveRow[]
}
