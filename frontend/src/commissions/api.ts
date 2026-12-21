import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { applicationKeys } from '../applications/api'
import { api } from '../lib/api'
import type { Currency } from '../lib/format'
import type { EligibilityCondition } from '../partners/types'
import type { ClaimDecision, ClaimReason, CollectionCash, CommissionDetail, CommissionsPage, CommissionStatus, SaveAmounts } from './types'

export const commissionKeys = {
  all: ['commissions'] as const,
  list: (filter: CommissionFilter) => ['commissions', 'list', filter] as const,
  detail: (id: string) => ['commissions', id] as const,
}

/** `open` hides what is settled (collected or closed); `all` shows everything. */
export interface CommissionFilter {
  status: CommissionStatus | 'open' | 'all'
  search: string
  page: number
}

export function useCommissions(filter: CommissionFilter) {
  const params = new URLSearchParams({ page: String(filter.page) })
  if (filter.status === 'all') params.set('all', 'true')
  else if (filter.status !== 'open') params.set('status', filter.status)
  if (filter.search.trim()) params.set('search', filter.search.trim())
  return useQuery({
    queryKey: commissionKeys.list(filter),
    queryFn: ({ signal }) => api.get<CommissionsPage>(`/commissions?${params}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useCommission(id: string) {
  return useQuery({ queryKey: commissionKeys.detail(id), queryFn: ({ signal }) => api.get<CommissionDetail>(`/commissions/${id}`, { signal }) })
}

/** Every change answers with the whole commission: it replaces the cached one, and lists and the application refresh. */
function useChange<T>(id: string, send: (body: T) => Promise<CommissionDetail>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: send,
    onSuccess: (detail) => {
      client.setQueryData(commissionKeys.detail(id), detail)
      void client.invalidateQueries({ queryKey: ['commissions', 'list'] })
      void client.invalidateQueries({ queryKey: applicationKeys.detail(detail.applicationId) })
      // Cash collected is a receipt in the treasury.
      void client.invalidateQueries({ queryKey: ['treasury'] })
      void client.invalidateQueries({ queryKey: ['commissions', 'cash'] })
    },
  })
}

export const useSaveAmounts = (id: string) =>
  useChange(id, (body: SaveAmounts) => api.put<CommissionDetail>(`/commissions/${id}`, body))

export const useSetConditions = (id: string) =>
  useChange(id, (met: EligibilityCondition[]) => api.put<CommissionDetail>(`/commissions/${id}/conditions`, { met }))

export const useConfirm = (id: string) =>
  useChange(id, (body: { amount: number | null; note: string | null }) => api.post<CommissionDetail>(`/commissions/${id}/confirm`, body))

export const useInvoice = (id: string) =>
  useChange(id, (body: { number: string; invoicedOn: string }) => api.post<CommissionDetail>(`/commissions/${id}/invoice`, body))

export const useCollect = (id: string) =>
  useChange(id, (form: FormData) => api.upload<CommissionDetail>(`/commissions/${id}/collections`, form))

export function useCollectionCash(currency: Currency, enabled: boolean) {
  return useQuery({
    queryKey: ['commissions', 'cash', currency],
    queryFn: ({ signal }) => api.get<CollectionCash>(`/commissions/cash?currency=${currency}`, { signal }),
    enabled,
  })
}

export const useOpenClaim = (id: string) =>
  useChange(id, (body: { reason: ClaimReason; details: string }) => api.post<CommissionDetail>(`/commissions/${id}/claims`, body))

export const useDecideClaim = (id: string) =>
  useChange(
    id,
    ({ claimId, ...body }: { claimId: string; decision: ClaimDecision; approvedLoss: number | null; recoverFromAgent: boolean; note: string }) =>
      api.post<CommissionDetail>(`/commissions/claims/${claimId}/decide`, body),
  )
