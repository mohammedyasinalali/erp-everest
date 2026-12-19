import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { applicationKeys } from '../applications/api'
import { api } from '../lib/api'
import type { DisputeView, OpenDispute } from './types'

export const disputeKeys = {
  all: ['disputes'] as const,
  open: ['disputes', 'open'] as const,
  ofApplication: (id: string) => ['disputes', 'application', id] as const,
}

/** A settled dispute can move the application to another source, so the application refreshes with it. */
function useRefresh() {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: disputeKeys.all }),
      client.invalidateQueries({ queryKey: applicationKeys.all }),
      client.invalidateQueries({ queryKey: ['students'] }),
    ])
}

export function useApplicationDisputes(applicationId: string) {
  return useQuery({
    queryKey: disputeKeys.ofApplication(applicationId),
    queryFn: ({ signal }) => api.get<DisputeView[]>(`/applications/${applicationId}/disputes`, { signal }),
  })
}

/** Open disputes the signed-in user may settle. */
export function useOpenDisputes() {
  return useQuery({
    queryKey: disputeKeys.open,
    queryFn: ({ signal }) => api.get<DisputeView[]>('/disputes', { signal }),
  })
}

export function useOpenDispute(applicationId: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: OpenDispute) => api.post<DisputeView>(`/applications/${applicationId}/disputes`, body),
    onSuccess: refresh,
  })
}

export function useResolveDispute() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, ...body }: { id: string; winnerClaimId: string; decision: string }) =>
      api.post<DisputeView>(`/disputes/${id}/resolve`, body),
    onSuccess: refresh,
  })
}
