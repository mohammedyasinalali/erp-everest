import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { NamedRef } from '../students/types'
import type { LeadDetail, LeadsPage, LeadView, ProgramPrice, SaveLead, SaveOffer } from './types'

export const leadKeys = {
  all: ['leads'] as const,
  list: (view: LeadView, search: string, page: number) => ['leads', 'list', view, search, page] as const,
  detail: (id: string) => ['leads', id] as const,
  price: (programId: string) => ['leads', 'price', programId] as const,
}

export function useLeads(view: LeadView, search: string, page: number) {
  const params = new URLSearchParams({ page: String(page) })
  if (view !== 'open') params.set('view', view)
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    queryKey: leadKeys.list(view, search.trim(), page),
    queryFn: ({ signal }) => api.get<LeadsPage>(`/leads?${params}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useLead(id: string) {
  return useQuery({ queryKey: leadKeys.detail(id), queryFn: ({ signal }) => api.get<LeadDetail>(`/leads/${id}`, { signal }) })
}

export function useConsultants(enabled: boolean) {
  return useQuery({
    queryKey: ['leads', 'consultants'],
    queryFn: ({ signal }) => api.get<NamedRef[]>('/leads/consultants', { signal }),
    enabled,
  })
}

export function useProgramPrice(programId: string | null) {
  return useQuery({
    queryKey: leadKeys.price(programId ?? ''),
    queryFn: ({ signal }) => api.get<ProgramPrice>(`/leads/program-price/${programId}`, { signal }),
    enabled: !!programId,
  })
}

export function useCreateLead() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: SaveLead) => api.post<LeadDetail>('/leads', body),
    onSuccess: () => client.invalidateQueries({ queryKey: ['leads', 'list'] }),
  })
}

/** Every change answers with the whole inquiry: it replaces the cached one, and the lists refresh. */
function useChange<T>(id: string, send: (body: T) => Promise<LeadDetail>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: send,
    onSuccess: (detail) => {
      client.setQueryData(leadKeys.detail(id), detail)
      void client.invalidateQueries({ queryKey: ['leads', 'list'] })
      if (detail.student) void client.invalidateQueries({ queryKey: ['students'] })
    },
  })
}

export const useUpdateLead = (id: string) => useChange(id, (body: SaveLead) => api.put<LeadDetail>(`/leads/${id}`, body))

export const useAddNote = (id: string) =>
  useChange(id, (body: { text: string; nextFollowUpOn: string | null }) => api.post<LeadDetail>(`/leads/${id}/notes`, body))

export const useMarkLost = (id: string) => useChange(id, (reason: string) => api.post<LeadDetail>(`/leads/${id}/lost`, { reason }))

export const useReopen = (id: string) => useChange(id, () => api.post<LeadDetail>(`/leads/${id}/reopen`))

export const useConvert = (id: string) =>
  useChange(id, (body: { passportNumber: string; passportCountry: string; nationality: string | null; birthDate: string | null }) =>
    api.post<LeadDetail>(`/leads/${id}/convert`, body),
  )

export const useSaveOffer = (id: string) => useChange(id, (body: SaveOffer) => api.put<LeadDetail>(`/leads/${id}/offer`, body))

export const useDecideOffer = (id: string) =>
  useChange(id, ({ approve, note }: { approve: boolean; note: string | null }) =>
    api.post<LeadDetail>(`/leads/${id}/offer/${approve ? 'approve' : 'reject'}`, { note }),
  )

export function useSetFloor(programId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (minimumPrice: number | null) => api.put<ProgramPrice>(`/leads/program-price/${programId}`, { minimumPrice }),
    onSuccess: (price) => client.setQueryData(leadKeys.price(programId), price),
  })
}
