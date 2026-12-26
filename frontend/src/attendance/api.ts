import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { AttendanceMatter, EmployeeAttendance, MyAttendance, ScheduleInput, ScheduleRow, TeamAttendance, TimesInput } from './types'

const all = ['attendance'] as const

export function useMyAttendance(month: string) {
  return useQuery({
    queryKey: [...all, 'mine', month],
    queryFn: ({ signal }) => api.get<MyAttendance>(`/me/attendance?month=${month}`, { signal }),
    placeholderData: (previous) => previous,
    retry: false,
  })
}

/** The employees whose attendance the user decides on. */
export function useTeamAttendance() {
  return useQuery({ queryKey: [...all, 'team'], queryFn: ({ signal }) => api.get<TeamAttendance>('/attendance/team', { signal }) })
}

export function useEmployeeAttendance(id: string, month: string) {
  return useQuery({
    queryKey: [...all, 'employee', id, month],
    queryFn: ({ signal }) => api.get<EmployeeAttendance>(`/attendance/employees/${id}?month=${month}`, { signal }),
    placeholderData: (previous) => (previous?.id === id ? previous : undefined),
  })
}

function useChange<T, R = void>(mutationFn: (input: T) => Promise<R>) {
  const client = useQueryClient()
  // Also after a refusal: someone may have decided or pressed the button elsewhere.
  return useMutation({ mutationFn, onSettled: () => client.invalidateQueries({ queryKey: all }) })
}

export type AttendanceButton = 'check-in' | 'check-out' | 'break/start' | 'break/end'

export const usePress = () => useChange((button: AttendanceButton) => api.post<void>(`/me/attendance/${button}`))

export const useExcuse = () =>
  useChange(({ day, ...body }: { day: string; matter: AttendanceMatter; excuse: string }) => api.post<void>(`/me/attendance/${day}/excuse`, body))

export const useAskCorrection = () =>
  useChange(({ day, times }: { day: string; times: TimesInput }) => api.post<void>(`/me/attendance/${day}/correction`, times))

export const useSaveSchedule = (employeeId: string) =>
  useChange((body: ScheduleInput) => api.post<ScheduleRow[]>(`/attendance/employees/${employeeId}/schedules`, body))

export const useEnterTimes = () =>
  useChange(({ employeeId, day, times }: { employeeId: string; day: string; times: TimesInput }) =>
    api.put<void>(`/attendance/employees/${employeeId}/days/${day}`, times))

export const useDecideAttendance = () =>
  useChange(({ employeeId, day, ...body }: { employeeId: string; day: string; matter: AttendanceMatter; approve: boolean; note?: string }) =>
    api.post<void>(`/attendance/employees/${employeeId}/days/${day}/decide`, body))
