import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { employeeKeys } from '../employees/api'
import { api } from '../lib/api'
import type { AssetRow, DepartureFile, DepartureRow, DepartureStatus, SaveAsset } from './types'

const keys = {
  all: ['departures'] as const,
  assets: (employeeId: string) => ['employee-assets', employeeId] as const,
}

export function useAssets(employeeId: string) {
  return useQuery({
    queryKey: keys.assets(employeeId),
    queryFn: ({ signal }) => api.get<AssetRow[]>(`/employees/${employeeId}/assets`, { signal }),
  })
}

/** What an employee holds shows on their page and in their departure file; tasks handed over move in the task lists. */
function useRefresh() {
  const client = useQueryClient()
  return () => {
    void client.invalidateQueries({ queryKey: ['employee-assets'] })
    void client.invalidateQueries({ queryKey: keys.all })
    void client.invalidateQueries({ queryKey: employeeKeys.all })
    void client.invalidateQueries({ queryKey: ['tasks'] })
    void client.invalidateQueries({ queryKey: ['nav-counts'] })
  }
}

export function useSaveAsset(employeeId: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, body }: { id?: string; body: SaveAsset }) =>
      id ? api.put<AssetRow>(`/employee-assets/${id}`, body) : api.post<AssetRow>(`/employees/${employeeId}/assets`, body),
    onSuccess: refresh,
  })
}

export function useReturnAsset() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, returnedOn, note }: { id: string; returnedOn: string; note: string | null }) =>
      api.post<AssetRow>(`/employee-assets/${id}/return`, { returnedOn, note }),
    onSuccess: refresh,
  })
}

export function useDepartures(status: DepartureStatus | '') {
  return useQuery({
    queryKey: [...keys.all, 'list', status],
    queryFn: ({ signal }) => api.get<DepartureRow[]>(`/departures${status ? `?status=${status}` : ''}`, { signal }),
    placeholderData: (previous) => previous,
  })
}

export function useDeparture(id: string) {
  return useQuery({
    queryKey: [...keys.all, id],
    queryFn: ({ signal }) => api.get<DepartureFile>(`/departures/${id}`, { signal }),
    retry: false,
  })
}

export function useOpenDeparture(employeeId: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { lastDay: string; reason: string | null }) => api.post<DepartureFile>(`/employees/${employeeId}/departure`, body),
    onSuccess: refresh,
  })
}

export type DepartureAction =
  | { action: 'stop'; note: string | null }
  | { action: 'handover'; until: string; permissions: string[]; note: string | null }
  | { action: 'complete'; note: string | null }
  | { action: 'cancel'; note: string }
  | { action: 'tasks/reassign'; toUserId: string }

export function useDepartureAction(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ action, ...body }: DepartureAction) => api.post<DepartureFile>(`/departures/${id}/${action}`, body),
    onSuccess: refresh,
  })
}
