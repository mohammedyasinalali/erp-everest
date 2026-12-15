import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { Currency } from '../lib/format'
import type {
  AllocationRow,
  CountRow,
  HolderOption,
  LocationRow,
  LocationView,
  MineView,
  MovementRow,
  ObligationRow,
  ObligationsView,
  ObligationView,
  PartyKind,
  PartyOption,
  SaveLocation,
  SaveObligation,
  SpendingView,
  TreasuryOverview,
} from './types'

export function useTreasury() {
  return useQuery({
    queryKey: ['treasury', 'overview'],
    queryFn: ({ signal }) => api.get<TreasuryOverview>('/treasury', { signal }),
  })
}

export function useMine(enabled = true) {
  return useQuery({
    queryKey: ['treasury', 'mine'],
    queryFn: ({ signal }) => api.get<MineView>('/treasury/mine', { signal }),
    enabled,
  })
}

export function useLocation(id: string) {
  return useQuery({
    queryKey: ['treasury', 'location', id],
    queryFn: ({ signal }) => api.get<LocationView>(`/treasury/locations/${id}`, { signal }),
  })
}

export function useHolders(enabled: boolean) {
  return useQuery({
    queryKey: ['treasury', 'holders'],
    queryFn: ({ signal }) => api.get<HolderOption[]>('/treasury/holders', { signal }),
    enabled,
  })
}

/** Every treasury change moves balances, so it refreshes the treasury and the dashboard's liquidity. */
function useTreasuryMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['treasury'] })
      void client.invalidateQueries({ queryKey: ['reports'] })
    },
  })
}

export function useSaveLocation() {
  return useTreasuryMutation(({ id, body }: { id?: string; body: SaveLocation | { name: string; holderId: string; close?: boolean } }) =>
    id ? api.put<LocationRow>(`/treasury/locations/${id}`, body) : api.post<LocationRow>('/treasury/locations', body),
  )
}

export function useRecordMovement() {
  return useTreasuryMutation((form: FormData) => api.upload<MovementRow>('/treasury/movements', form))
}

export type MovementAction = 'confirm' | 'decline' | 'approve' | 'reverse'

export function useMovementAction() {
  return useTreasuryMutation(({ id, action, reason }: { id: string; action: MovementAction; reason?: string }) =>
    api.post<MovementRow>(`/treasury/movements/${id}/${action}`, reason === undefined ? {} : { reason }),
  )
}

export function useAttachEvidence() {
  return useTreasuryMutation(({ id, file }: { id: string; file: File }) => {
    const form = new FormData()
    form.append('file', file)
    return api.upload<MovementRow>(`/treasury/movements/${id}/evidence`, form)
  })
}

export function useCount() {
  return useTreasuryMutation(({ id, counted }: { id: string; counted: number }) =>
    api.post<CountRow>(`/treasury/locations/${id}/counts`, { counted }),
  )
}

export function useResolveCount() {
  return useTreasuryMutation(({ id, reason }: { id: string; reason: string }) =>
    api.post<CountRow>(`/treasury/counts/${id}/resolve`, { reason }),
  )
}

export function useCloseBooks() {
  return useTreasuryMutation((body: { through: string; note: string | null }) => api.post('/treasury/closes', body))
}

export function useSaveSpending() {
  return useTreasuryMutation((monthly: Partial<Record<Currency, number>>) => api.put<SpendingView>('/treasury/spending', { monthly }))
}

export interface ObligationFilters {
  direction?: string
  kind?: string
  all?: boolean
}

export function useObligations(filters: ObligationFilters) {
  const params = new URLSearchParams()
  if (filters.direction) params.set('direction', filters.direction)
  if (filters.kind) params.set('kind', filters.kind)
  if (filters.all) params.set('all', 'true')
  const qs = params.toString()
  return useQuery({
    queryKey: ['treasury', 'obligations', filters],
    queryFn: ({ signal }) => api.get<ObligationsView>(`/treasury/obligations${qs ? `?${qs}` : ''}`, { signal }),
  })
}

export function useObligation(id: string) {
  return useQuery({
    queryKey: ['treasury', 'obligation', id],
    queryFn: ({ signal }) => api.get<ObligationView>(`/treasury/obligations/${id}`, { signal }),
  })
}

export function useParties(kind: PartyKind, q: string, enabled: boolean) {
  return useQuery({
    queryKey: ['treasury', 'parties', kind, q],
    queryFn: ({ signal }) => api.get<PartyOption[]>(`/treasury/parties?kind=${kind}&q=${encodeURIComponent(q)}`, { signal }),
    enabled: enabled && kind !== 'Other',
  })
}

export function useSaveObligation() {
  return useTreasuryMutation((body: SaveObligation) => api.post<ObligationRow>('/treasury/obligations', body))
}

export function useCancelObligation() {
  return useTreasuryMutation(({ id, reason }: { id: string; reason: string }) =>
    api.post<ObligationRow>(`/treasury/obligations/${id}/cancel`, { reason }),
  )
}

export function useAllocate() {
  return useTreasuryMutation((form: FormData) => api.upload<AllocationRow>('/treasury/allocations', form))
}

export function useReverseAllocation() {
  return useTreasuryMutation(({ id, reason }: { id: string; reason: string }) =>
    api.post<AllocationRow>(`/treasury/allocations/${id}/reverse`, { reason }),
  )
}
