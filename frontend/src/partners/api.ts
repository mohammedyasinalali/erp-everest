import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { applicationKeys } from '../applications/api'
import type { ApplicationDetail } from '../applications/types'
import { api } from '../lib/api'
import type { Money } from '../lib/format'
import type { NewPartner, PartnerDetail, PartnerRow, RouteOption, SaveTerms } from './types'

export const partnerKeys = {
  all: ['partners'] as const,
  detail: (id: string) => ['partners', id] as const,
}

function useRefresh() {
  const client = useQueryClient()
  return () => client.invalidateQueries({ queryKey: partnerKeys.all })
}

export function usePartners() {
  return useQuery({ queryKey: partnerKeys.all, queryFn: ({ signal }) => api.get<PartnerRow[]>('/partners', { signal }) })
}

export function usePartner(id: string) {
  return useQuery({ queryKey: partnerKeys.detail(id), queryFn: ({ signal }) => api.get<PartnerDetail>(`/partners/${id}`, { signal }) })
}

export function useCreatePartner() {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (body: NewPartner) => api.post<PartnerDetail>('/partners', body), onSuccess: refresh })
}

export function useNewDraft(partnerId: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { currency: string; effectiveFrom: string }) => api.post<PartnerDetail>(`/partners/${partnerId}/agreements`, body),
    onSuccess: refresh,
  })
}

export function useSaveTerms() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, terms }: { id: string; terms: SaveTerms }) => api.put<PartnerDetail>(`/agreements/${id}`, terms),
    onSuccess: refresh,
  })
}

export function useActivate() {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (id: string) => api.post<PartnerDetail>(`/agreements/${id}/activate`), onSuccess: refresh })
}

export function useEndAgreement() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, lastDay }: { id: string; lastDay: string }) => api.post<PartnerDetail>(`/agreements/${id}/end`, { lastDay }),
    onSuccess: refresh,
  })
}

export function useDeleteDraft() {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (id: string) => api.delete<void>(`/agreements/${id}`), onSuccess: refresh })
}

/** A worked example: what the version, or one of its rules, gives on a fee. */
export function useCalculation(id: string, fee: number | null, rule: number) {
  return useQuery({
    queryKey: ['partners', 'calculate', id, fee, rule],
    queryFn: ({ signal }) => api.get<{ commission: Money | null }>(`/agreements/${id}/calculate?fee=${fee}&rule=${rule}`, { signal }),
    enabled: fee !== null && fee > 0,
  })
}

/** The faculties taught at the universities an agreement covers. */
export function useFaculties(universityIds: string[]) {
  const query = universityIds.map((id) => `universityIds=${id}`).join('&')
  return useQuery({
    queryKey: ['partners', 'faculties', query],
    queryFn: ({ signal }) => api.get<string[]>(`/partners/faculties?${query}`, { signal }),
    enabled: universityIds.length > 0,
  })
}

export function useRoutes(applicationId: string, enabled: boolean) {
  return useQuery({
    queryKey: ['applications', applicationId, 'routes'],
    queryFn: ({ signal }) => api.get<RouteOption[]>(`/applications/${applicationId}/routes`, { signal }),
    enabled,
  })
}

export function useSetRoute(applicationId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: { agreementId: string; note: string | null }) => api.put<ApplicationDetail>(`/applications/${applicationId}/route`, body),
    onSuccess: (detail) => {
      client.setQueryData(applicationKeys.detail(applicationId), detail)
      void client.invalidateQueries({ queryKey: partnerKeys.all })
    },
  })
}
