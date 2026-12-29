import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { Currency } from '../lib/format'
import type {
  AllocationRow,
  AllocationBase,
  AssetRow,
  AssetsView,
  AllocationView,
  BudgetMonthView,
  BudgetRow,
  CostCentreRow,
  CountRow,
  FounderView,
  OverrunRow,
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
  SaveAsset,
  SaveLocation,
  SaveObligation,
  SpendingView,
  TreasuryOverview,
} from './types'

export function useTreasury(enabled = true) {
  return useQuery({
    queryKey: ['treasury', 'overview'],
    queryFn: ({ signal }) => api.get<TreasuryOverview>('/treasury', { signal }),
    enabled,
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

export function useFounder(enabled = true) {
  return useQuery({
    queryKey: ['treasury', 'founder'],
    queryFn: ({ signal }) => api.get<FounderView>('/treasury/founder', { signal }),
    enabled,
  })
}

export function useAddFounderEntry() {
  return useTreasuryMutation((form: FormData) => api.upload<FounderView>('/treasury/founder/entries', form))
}

export function useCancelFounderEntry() {
  return useTreasuryMutation(({ id, reason }: { id: string; reason: string }) =>
    api.post<FounderView>(`/treasury/founder/entries/${id}/cancel`, { reason }),
  )
}

export function useAssets() {
  return useQuery({ queryKey: ['treasury', 'assets'], queryFn: ({ signal }) => api.get<AssetsView>('/treasury/assets', { signal }) })
}

export function useSaveAsset() {
  return useTreasuryMutation(({ id, body }: { id?: string; body: SaveAsset }) =>
    id ? api.put<AssetRow>(`/treasury/assets/${id}`, body) : api.post<AssetRow>('/treasury/assets', body),
  )
}

export function useRemoveAsset() {
  return useTreasuryMutation(({ id, on, reason }: { id: string; on: string; reason: string }) =>
    api.post<AssetRow>(`/treasury/assets/${id}/remove`, { on, reason }),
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

export function useObligations(filters: ObligationFilters, enabled = true) {
  const params = new URLSearchParams()
  if (filters.direction) params.set('direction', filters.direction)
  if (filters.kind) params.set('kind', filters.kind)
  if (filters.all) params.set('all', 'true')
  const qs = params.toString()
  return useQuery({
    queryKey: ['treasury', 'obligations', filters],
    queryFn: ({ signal }) => api.get<ObligationsView>(`/treasury/obligations${qs ? `?${qs}` : ''}`, { signal }),
    enabled,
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

// ── Budgets and cost centres (R08-02) ─────────────────────────────────────

export function useBudgetMonth(month: string) {
  return useQuery({
    queryKey: ['treasury', 'budgets', month],
    queryFn: ({ signal }) => api.get<BudgetMonthView>(`/treasury/budgets?month=${month}`, { signal }),
  })
}

export function useCostCentres(enabled: boolean) {
  return useQuery({
    queryKey: ['treasury', 'cost-centres'],
    queryFn: ({ signal }) => api.get<CostCentreRow[]>('/treasury/budgets/cost-centres', { signal }),
    enabled,
    staleTime: 60_000,
  })
}

export function useAllocation(from: string, to: string, currency: Currency) {
  return useQuery({
    queryKey: ['treasury', 'allocation', from, to, currency],
    queryFn: ({ signal }) =>
      api.get<AllocationView>(`/treasury/budgets/allocation?from=${from}&to=${to}&currency=${currency}`, { signal }),
  })
}

export interface SaveCostCentre {
  code?: string
  name: string
  department?: string | null
  allocationBase: AllocationBase
  isActive: boolean
}

export function useSaveCostCentre() {
  return useTreasuryMutation(({ id, body }: { id?: string; body: SaveCostCentre }) =>
    id ? api.put<CostCentreRow>(`/treasury/budgets/cost-centres/${id}`, body) : api.post<CostCentreRow>('/treasury/budgets/cost-centres', body),
  )
}

export function useProposeBudget() {
  return useTreasuryMutation(
    (body: { costCentreId: string; month: string; currency: Currency; amount: number; note: string | null }) =>
      api.post<BudgetRow>('/treasury/budgets', body),
  )
}

export function useDecideBudget() {
  return useTreasuryMutation(({ id, approve, note }: { id: string; approve: boolean; note?: string }) =>
    api.post(`/treasury/budgets/${id}/decide`, { approve, note: note ?? null }),
  )
}

export function useRequestOverrun() {
  return useTreasuryMutation(
    (body: { costCentreId: string; month: string; currency: Currency; amount: number; reason: string }) =>
      api.post<OverrunRow>('/treasury/budgets/overruns', body),
  )
}

export function useDecideOverrun() {
  return useTreasuryMutation(({ id, approve, note }: { id: string; approve: boolean; note?: string }) =>
    api.post<OverrunRow>(`/treasury/budgets/overruns/${id}/decide`, { approve, note: note ?? null }),
  )
}
