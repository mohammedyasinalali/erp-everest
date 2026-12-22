import { can, type CurrentUser } from '../auth/types'
import type { NamedRef } from '../students/types'

/** Who gives tasks (the CEO, the deputy, the managers): nobody else sees a way to add one. */
export function mayGiveTasks(user: CurrentUser | null | undefined): boolean {
  return user?.role === 'Admin' || can(user, 'tasks.assign')
}

export type TaskView = 'Mine' | 'Created' | 'All'
export type TaskFilter = 'Open' | 'Overdue' | 'Awaiting' | 'Done' | 'All'
export type TaskStatus = 'Open' | 'AwaitingApproval' | 'Done'
export type TaskPriority = 'Normal' | 'High'
export type Department = 'Management' | 'Agents' | 'Admissions' | 'Documents' | 'HumanResources' | 'Finance' | 'Sales' | 'Marketing' | 'IT'

export const departmentList: Department[] = ['Management', 'Agents', 'Admissions', 'Documents', 'HumanResources', 'Finance', 'Sales', 'Marketing', 'IT']

export interface TaskRow {
  id: string
  title: string
  description: string | null
  department: Department
  priority: TaskPriority
  status: TaskStatus
  dueOn: string | null
  overdue: boolean
  requiresApproval: boolean
  assignee: NamedRef | null
  createdBy: NamedRef
  student: NamedRef | null
  agent: NamedRef | null
  returnNote: string | null
  createdAt: string
  completedAt: string | null
  canEdit: boolean
  canComplete: boolean
  canApprove: boolean
}

export interface SaveTask {
  title: string
  description: string | null
  department: Department
  assigneeId: string | null
  dueOn: string | null
  priority: TaskPriority
  requiresApproval: boolean
  studentId: string | null
  agentId: string | null
}

export interface TasksSummary {
  open: number
  overdue: number
  awaitingMyApproval: number
  mineOpen: number
  departments: { department: Department; done: number; total: number }[]
}
