import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Permission } from '../auth/types'
import { api } from '../lib/api'
import type { NamedRef } from '../students/types'
import { employeeKeys } from './api'
import type { Department } from './types'

export type AssetKind = 'Device' | 'Account' | 'Key' | 'Other'
export const assetKinds: AssetKind[] = ['Device', 'Account', 'Key', 'Other']

/** Something of the company an employee holds: a device, an outside account, a key (R09-04). */
export interface AssetRow {
  id: string
  kind: AssetKind
  name: string
  identifier: string | null
  givenOn: string
  returnedOn: string | null
  returnNote: string | null
  returnedTo: NamedRef | null
  note: string | null
}

export type DepartureDecision = 'Pending' | 'Stop' | 'Handover'
export type DepartureStatus = 'Open' | 'Completed' | 'Cancelled'

export interface DepartureView {
  id: string
  employee: NamedRef
  userId: string | null
  position: string | null
  accountActive: boolean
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
  handoverOver: boolean
  closedBy: NamedRef | null
  closedAt: string | null
  settlementNote: string | null
  checklist: { assetsHeld: AssetRow[]; openTasks: NamedRef[]; cashLocations: NamedRef[]; extraPermissions: number; students: number; settled: boolean }
  positionPermissions: Permission[]
}

const keys = {
  assets: (employeeId: string) => ['employees', employeeId, 'assets'] as const,
  departure: (employeeId: string) => ['employees', employeeId, 'departure'] as const,
  candidates: ['departures', 'candidates'] as const,
}

function useRefresh(employeeId: string) {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: employeeKeys.all }),
      client.invalidateQueries({ queryKey: keys.assets(employeeId) }),
      client.invalidateQueries({ queryKey: keys.departure(employeeId) }),
      client.invalidateQueries({ queryKey: keys.candidates }),
      client.invalidateQueries({ queryKey: ['tasks'] }),
      client.invalidateQueries({ queryKey: ['students'] }),
    ])
}

export function useAssets(employeeId: string) {
  return useQuery({
    queryKey: keys.assets(employeeId),
    queryFn: ({ signal }) => api.get<AssetRow[]>(`/employees/${employeeId}/assets`, { signal }),
  })
}

export interface SaveAsset {
  kind: AssetKind
  name: string
  identifier: string | null
  givenOn: string | null
  note: string | null
}

export function useAddAsset(employeeId: string) {
  const refresh = useRefresh(employeeId)
  return useMutation({
    mutationFn: (body: SaveAsset) => api.post<AssetRow>(`/employees/${employeeId}/assets`, body),
    onSuccess: refresh,
  })
}

export function useReturnAsset(employeeId: string) {
  const refresh = useRefresh(employeeId)
  return useMutation({
    mutationFn: ({ id, note }: { id: string; note: string | null }) => api.post<AssetRow>(`/employee-assets/${id}/return`, { note }),
    onSuccess: refresh,
  })
}

/** The departure in progress or the latest one; null when the employee never had one. */
export function useDeparture(employeeId: string) {
  return useQuery({
    queryKey: keys.departure(employeeId),
    queryFn: async ({ signal }) => (await api.get<DepartureView | undefined>(`/employees/${employeeId}/departure`, { signal })) ?? null,
  })
}

/** An employee whose departure can be started: still with the company, with none in progress. */
export interface DepartureCandidate {
  id: string
  name: string
  department: Department
  hiredOn: string
}

/** For whoever holds departures.open: the names to choose from, without the employees' pages. */
export function useDepartureCandidates() {
  return useQuery({
    queryKey: keys.candidates,
    queryFn: ({ signal }) => api.get<DepartureCandidate[]>('/departures/candidates', { signal }),
  })
}

export function useOpenDeparture(employeeId: string) {
  const refresh = useRefresh(employeeId)
  return useMutation({
    mutationFn: (body: { lastDay: string; reason: string | null }) => api.post<DepartureView>(`/employees/${employeeId}/departure`, body),
    onSuccess: refresh,
  })
}

export type DepartureAction =
  | { action: 'decide'; decision: 'Stop' | 'Handover'; note: string | null; handoverUntil?: string; permissions?: string[] }
  | { action: 'reassign-tasks' | 'reassign-students'; toUserId: string }
  | { action: 'complete' | 'cancel'; note: string | null }

export function useDepartureAction(employeeId: string, departureId: string) {
  const refresh = useRefresh(employeeId)
  return useMutation({
    mutationFn: ({ action, ...body }: DepartureAction) => api.post<DepartureView>(`/departures/${departureId}/${action}`, body),
    onSuccess: refresh,
  })
}
