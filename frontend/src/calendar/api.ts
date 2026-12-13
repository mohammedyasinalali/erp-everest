import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { employeeKeys } from '../employees/api'
import { api } from '../lib/api'

export type DayOfWeek = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday'

/** Monday first, the way the week is usually shown in Turkey. */
export const weekDays: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday']

export interface Holiday {
  id: string
  name: string
  startsOn: string
  endsOn: string
}

export interface CompanyCalendar {
  weekendDays: DayOfWeek[]
  holidays: Holiday[]
  /** Admins and HR can change it. */
  canEdit: boolean
}

const key = ['calendar'] as const

export function useCalendar() {
  return useQuery({
    queryKey: key,
    queryFn: ({ signal }) => api.get<CompanyCalendar>('/calendar', { signal }),
    staleTime: 5 * 60_000,
  })
}

/** Leave day counts and balances are worked out from the calendar, so refresh them with it. */
function useRefresh() {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: key }),
      client.invalidateQueries({ queryKey: employeeKeys.all }),
      client.invalidateQueries({ queryKey: employeeKeys.mine }),
    ])
}

export function useSetWeekend() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (weekendDays: DayOfWeek[]) => api.put<void>('/calendar/weekend', { weekendDays }),
    onSuccess: refresh,
  })
}

export function useAddHoliday() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (holiday: Omit<Holiday, 'id'>) => api.post<Holiday>('/calendar/holidays', holiday),
    onSuccess: refresh,
  })
}

export function useDeleteHoliday() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`/calendar/holidays/${id}`),
    onSuccess: refresh,
  })
}

const dayIndex: Record<DayOfWeek, number> = {
  Sunday: 0,
  Monday: 1,
  Tuesday: 2,
  Wednesday: 3,
  Thursday: 4,
  Friday: 5,
  Saturday: 6,
}

/** Working days between two YYYY-MM-DD dates, both included — the same rule as the server. */
export function workingDaysBetween(from: string, to: string, calendar?: Pick<CompanyCalendar, 'weekendDays' | 'holidays'>): number {
  if (!from || !to || to < from) return 0
  const weekend = new Set((calendar?.weekendDays ?? ['Saturday', 'Sunday']).map((d) => dayIndex[d]))
  const holidays = new Set<string>()
  for (const h of calendar?.holidays ?? []) {
    for (const d = new Date(`${h.startsOn}T00:00:00Z`); d <= new Date(`${h.endsOn}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + 1)) {
      holidays.add(d.toISOString().slice(0, 10))
    }
  }
  let count = 0
  for (const d = new Date(`${from}T00:00:00Z`); d <= new Date(`${to}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + 1)) {
    if (!weekend.has(d.getUTCDay()) && !holidays.has(d.toISOString().slice(0, 10))) count++
  }
  return count
}
