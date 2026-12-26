import type { DayOfWeek } from '../calendar/api'
import type { Department, LeaveType } from '../employees/types'

export type AttendanceMatter = 'Late' | 'EarlyLeave' | 'Absence' | 'Overtime' | 'Correction'
export type AttendanceState = 'Off' | 'Holiday' | 'OnLeave' | 'Expected' | 'Present' | 'Absent'
export type AttendanceStep = 'CheckIn' | 'Working' | 'OnBreak' | 'Done'

export interface ShiftDay {
  day: DayOfWeek
  /** "09:00:00", the company's local time like every time here. */
  startsAt: string
  endsAt: string
}

export interface ScheduleRow {
  id: string
  effectiveFrom: string
  days: ShiftDay[]
  breakMinutes: number
  setBy: string | null
}

export interface AttendanceRequestRow {
  id: string
  matter: AttendanceMatter
  excuse: string | null
  /** The times a correction asks for. */
  checkedInAt: string | null
  checkedOutAt: string | null
  breakMinutes: number | null
  status: 'Pending' | 'Approved' | 'Rejected'
  decidedBy: string | null
  decisionNote: string | null
}

export interface AttendanceRow {
  day: string
  state: AttendanceState
  shift: { startsAt: string; endsAt: string } | null
  leave: LeaveType | null
  checkedInAt: string | null
  checkedOutAt: string | null
  breakStartedAt: string | null
  breakMinutes: number
  workedMinutes: number | null
  lateMinutes: number
  earlyMinutes: number
  overtimeMinutes: number
  missingCheckOut: boolean
  enteredBy: string | null
  note: string | null
  requests: AttendanceRequestRow[]
  /** Waiting for the manager, with or without an excuse: no effect until decided. */
  undecided: AttendanceMatter[]
}

export interface MyAttendance {
  fullName: string
  today: string
  step: AttendanceStep
  current: AttendanceRow | null
  schedule: ScheduleRow | null
  nextSchedule: ScheduleRow | null
  days: AttendanceRow[]
}

export interface EmployeeAttendance {
  id: string
  fullName: string
  jobTitle: string
  department: Department
  today: string
  schedules: ScheduleRow[]
  days: AttendanceRow[]
}

export interface TeamMember {
  id: string
  fullName: string
  jobTitle: string
  department: Department
  hasSchedule: boolean
  today: AttendanceRow | null
}

export interface TeamAttendance {
  today: string
  members: TeamMember[]
  review: { employeeId: string; employee: string; day: AttendanceRow }[]
}

export interface TimesInput {
  checkedInAt: string
  checkedOutAt: string | null
  breakMinutes: number
  note: string
}

export interface ScheduleInput {
  effectiveFrom: string
  breakMinutes: number
  days: ShiftDay[]
}
