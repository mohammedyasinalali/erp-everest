import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type {
  AvailableUser,
  Department,
  EmployeeListItem,
  EmployeeProfile,
  EmployeeStatus,
  EmployeesSummary,
  LeaveInput,
  LeaveRow,
  ManagerOption,
  MyLeave,
  PendingLeave,
  SaveEmployee,
} from './types'

export const employeeKeys = {
  all: ['employees'] as const,
  mine: ['my-leave'] as const,
}
const keys = employeeKeys

export function useEmployees(filters: { department: Department | ''; status: EmployeeStatus; search: string }) {
  const params = new URLSearchParams({ status: filters.status })
  if (filters.department) params.set('department', filters.department)
  if (filters.search.trim()) params.set('search', filters.search.trim())
  return useQuery({
    queryKey: [...keys.all, 'list', filters.department, filters.status, filters.search.trim()],
    queryFn: ({ signal }) => api.get<EmployeeListItem[]>(`/employees?${params}`, { signal }),
    placeholderData: (previous) => previous,
  })
}

export function useEmployeesSummary() {
  return useQuery({
    queryKey: [...keys.all, 'summary'],
    queryFn: ({ signal }) => api.get<EmployeesSummary>('/employees/summary', { signal }),
  })
}

/** Requests going up the chain: all of them for management, a manager's team's for a manager. */
export function usePendingLeave({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    queryKey: [...keys.all, 'pending'],
    queryFn: ({ signal }) => api.get<PendingLeave[]>('/leave-requests/pending', { signal }),
    enabled,
  })
}

/** Company accounts that can be someone's direct manager. */
export function useManagers(enabled: boolean) {
  return useQuery({
    queryKey: [...keys.all, 'managers'],
    queryFn: ({ signal }) => api.get<ManagerOption[]>('/employees/managers', { signal }),
    enabled,
  })
}

export function useEmployee(id: string) {
  return useQuery({
    queryKey: [...keys.all, id],
    queryFn: ({ signal }) => api.get<EmployeeProfile>(`/employees/${id}`, { signal }),
  })
}

export function useAvailableUsers(enabled: boolean) {
  return useQuery({
    queryKey: [...keys.all, 'available-users'],
    queryFn: ({ signal }) => api.get<AvailableUser[]>('/employees/available-users', { signal }),
    enabled,
  })
}

export function useMyLeave() {
  return useQuery({
    queryKey: keys.mine,
    queryFn: ({ signal }) => api.get<MyLeave>('/me/leave', { signal }),
    retry: false,
  })
}

/**
 * Leave changes show up in the employee screens and in "my leave", and pending requests are counted
 * on the dashboard and in the sidebar badge: refresh them all.
 */
function useRefresh() {
  const client = useQueryClient()
  return () => {
    void client.invalidateQueries({ queryKey: keys.all })
    void client.invalidateQueries({ queryKey: keys.mine })
    void client.invalidateQueries({ queryKey: ['dashboard'] })
    void client.invalidateQueries({ queryKey: ['nav-counts'] })
  }
}

export function useSaveEmployee(id?: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: SaveEmployee) =>
      id ? api.put<EmployeeProfile>(`/employees/${id}`, body) : api.post<EmployeeProfile>('/employees', body),
    onSuccess: refresh,
  })
}

export function useEmployeeStatus(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: { action: 'left'; leftOn: string } | { action: 'reinstate' }) =>
      input.action === 'left'
        ? api.post<void>(`/employees/${id}/left`, { leftOn: input.leftOn })
        : api.post<void>(`/employees/${id}/reinstate`),
    onSuccess: refresh,
  })
}

export function useRecordLeave(employeeId: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: LeaveInput) => api.post<LeaveRow>(`/employees/${employeeId}/leave`, input),
    onSuccess: refresh,
  })
}

export function useReviewLeave() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, action, note }: { id: string; action: 'approve' | 'reject' | 'cancel'; note?: string }) =>
      api.post<void>(`/leave-requests/${id}/${action}`, action === 'cancel' ? undefined : { note: note ?? null }),
    onSettled: refresh,
  })
}

export function useRequestLeave() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: LeaveInput) => api.post<LeaveRow>('/me/leave', input),
    onSuccess: refresh,
  })
}

export function useCancelMyLeave() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (id: string) => api.post<void>(`/me/leave/${id}/cancel`),
    onSettled: refresh,
  })
}
