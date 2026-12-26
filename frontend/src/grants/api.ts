import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { Currency } from '../lib/format'
import type {
  GrantDetail,
  GrantIssuance,
  GrantOffsetOption,
  GrantOrigin,
  GrantReceiptOption,
  GrantResultsView,
  GrantSaleCancellation,
  GrantsView,
  GrantStatus,
  GrantTerms,
  SaveGrant,
  SellGrant,
  WithdrawalReason,
} from './types'

export const grantKeys = {
  all: ['grants'] as const,
  list: (status: GrantStatus | '') => ['grants', 'list', status] as const,
  detail: (id: string) => ['grants', id] as const,
  results: (from: string, to: string) => ['grants', 'results', from, to] as const,
}

export function useGrants(status: GrantStatus | '') {
  return useQuery({
    queryKey: grantKeys.list(status),
    queryFn: ({ signal }) => api.get<GrantsView>(`/grants${status ? `?status=${status}` : ''}`, { signal }),
  })
}

export function useGrant(id: string) {
  return useQuery({ queryKey: grantKeys.detail(id), queryFn: ({ signal }) => api.get<GrantDetail>(`/grants/${id}`, { signal }) })
}

export function useGrantResults(from: string, to: string) {
  return useQuery({
    queryKey: grantKeys.results(from, to),
    queryFn: ({ signal }) => api.get<GrantResultsView>(`/grants/results?from=${from}&to=${to}`, { signal }),
  })
}

/** Posted receipts with money still free, to pay a sale on the spot. */
export function useGrantReceipts(currency: Currency, enabled: boolean) {
  return useQuery({
    queryKey: ['grants', 'receipts', currency],
    queryFn: ({ signal }) => api.get<GrantReceiptOption[]>(`/grants/receipts?currency=${currency}`, { signal }),
    enabled,
  })
}

/** What the company owes an agent, to set a sale against. */
export function useGrantOffsets(agentId: string, currency: Currency) {
  return useQuery({
    queryKey: ['grants', 'offsets', agentId, currency],
    queryFn: ({ signal }) => api.get<GrantOffsetOption[]>(`/grants/offsets?agentId=${agentId}&currency=${currency}`, { signal }),
    enabled: !!agentId,
  })
}

function useGrantMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: grantKeys.all })
      // A sale moves what's owed in the treasury.
      void client.invalidateQueries({ queryKey: ['treasury'] })
    },
  })
}

export const useCreateGrant = () => useGrantMutation((body: SaveGrant) => api.post<GrantDetail>('/grants', body))

export const useGrantTerms = (id: string) =>
  useGrantMutation(
    (body: GrantTerms) => api.put<GrantDetail>(`/grants/${id}/terms`, body),
  )

export function useGrantOrigins(universityId: string) {
  return useQuery({
    queryKey: ['grants', 'origins', universityId],
    queryFn: ({ signal }) => api.get<GrantOrigin[]>(`/grants/origins${universityId ? `?universityId=${universityId}` : ''}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export const useTryGrant = (id: string) =>
  useGrantMutation((body: { application: string; on: string; note: string | null }) => api.post<GrantDetail>(`/grants/${id}/attempts`, body))

export const useAnswerAttempt = (id: string) =>
  useGrantMutation((body: { accepted: boolean; on: string; note: string | null }) => api.post<GrantDetail>(`/grants/attempts/${id}/answer`, body))

export const useRemoveAttempt = () => useGrantMutation((id: string) => api.delete<GrantDetail>(`/grants/attempts/${id}`))

export const useValueGrant = (id: string) =>
  useGrantMutation((valuation: number) => api.post<GrantDetail>(`/grants/${id}/value`, { valuation }))

export const useGrantMarket = (id: string) =>
  useGrantMutation((price: number | null) => api.post<GrantDetail>(`/grants/${id}/market-price`, { price }))

export const useApproveGrantLoss = (id: string) =>
  useGrantMutation((body: { floor: number; note: string }) => api.post<GrantDetail>(`/grants/${id}/loss-approval`, body))

export const useRequestGrantLoss = (id: string) =>
  useGrantMutation((body: { price: number; note: string | null }) => api.post<void>(`/grants/${id}/loss-request`, body))

export const useSellGrant = (id: string) => useGrantMutation((body: SellGrant) => api.post<GrantDetail>(`/grants/${id}/sell`, body))

export const useSwapGrant = (id: string) =>
  useGrantMutation(
    (body: {
      universityId: string
      nominalValue: number
      on: string | null
      validUntil: string | null
      faculties: string | null
      exceptions: string | null
      language: string | null
      note: string | null
      allowedAttempts: number | null
    }) => api.post<GrantDetail>(`/grants/${id}/swap`, body),
  )

export const useWithdrawGrant = (id: string) =>
  useGrantMutation((body: { reason: WithdrawalReason; on: string | null; note: string | null }) =>
    api.post<GrantDetail>(`/grants/${id}/withdraw`, body),
  )

export const useTrackSale = () =>
  useGrantMutation(({ id, ...body }: { id: string; application: string | null; issuance: GrantIssuance; deliveredOn: string | null }) =>
    api.post<GrantDetail>(`/grants/sales/${id}/track`, body),
  )

export const useCancelSale = () =>
  useGrantMutation(
    ({ id, ...body }: { id: string; reason: GrantSaleCancellation; refund: number | null; note: string; on: string | null }) =>
      api.post<GrantDetail>(`/grants/sales/${id}/cancel`, body),
  )
