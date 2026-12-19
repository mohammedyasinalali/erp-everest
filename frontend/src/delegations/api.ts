import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { DelegationOptions, DelegationRow } from './types'

const keys = { all: ['delegations'] as const, list: ['delegations', 'list'] as const, options: ['delegations', 'options'] as const }

export function useDelegations() {
  return useQuery({ queryKey: keys.list, queryFn: ({ signal }) => api.get<DelegationRow[]>('/delegations', { signal }) })
}

export function useDelegationOptions() {
  return useQuery({ queryKey: keys.options, queryFn: ({ signal }) => api.get<DelegationOptions>('/delegations/options', { signal }) })
}

function useRefresh() {
  const client = useQueryClient()
  return () => client.invalidateQueries({ queryKey: keys.all })
}

export function useRequestDelegation() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { delegateId: string; permissions: string[]; reason: string; endsAt: string }) =>
      api.post<DelegationRow>('/delegations', body),
    onSuccess: refresh,
  })
}

export function useDelegationAction() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, action, note }: { id: string; action: 'approve' | 'reject' | 'revoke'; note?: string | null }) =>
      api.post<DelegationRow>(`/delegations/${id}/${action}`, action === 'revoke' ? undefined : { note: note ?? null }),
    onSuccess: refresh,
  })
}
