import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { ProgramPage } from '../programs/types'
import type {
  ApprovePayout,
  AgentContact,
  AgentRate,
  AgreedShare,
  SaveAgentRate,
  AgentDocumentRow,
  AgentDocuments,
  AgentListFilter,
  AgentListItem,
  AgentProfile,
  AgentReport,
  AgentsSummary,
  AgentTransferRow,
  OwnerOption,
  PayoutResult,
  StaffCommissions,
  InstallmentRow,
  SaveAgentRequest,
} from './types'

export const agentKeys = {
  all: ['agents'] as const,
  list: (filter: AgentListFilter, search: string) => ['agents', 'list', filter, search] as const,
  summary: ['agents', 'summary'] as const,
  detail: (id: string) => ['agents', id] as const,
  tab: (id: string, tab: string) => ['agents', id, tab] as const,
}

/** `enabled: false` holds the request back (e.g. until a dialog that picks an agent opens). */
export function useAgents(filter: AgentListFilter, search: string, { enabled = true }: { enabled?: boolean } = {}) {
  const params = new URLSearchParams({ filter })
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    queryKey: agentKeys.list(filter, search.trim()),
    queryFn: ({ signal }) => api.get<AgentListItem[]>(`/agents?${params}`, { signal }),
    placeholderData: (previous) => previous,
    enabled,
  })
}

export function useAgentsSummary() {
  return useQuery({
    queryKey: agentKeys.summary,
    queryFn: ({ signal }) => api.get<AgentsSummary>('/agents/summary', { signal }),
  })
}

export function useAgent(id: string) {
  return useQuery({
    queryKey: agentKeys.detail(id),
    queryFn: ({ signal }) => api.get<AgentProfile>(`/agents/${id}`, { signal }),
  })
}

export function useAgentInstallments(id: string) {
  return useQuery({
    queryKey: agentKeys.tab(id, 'installments'),
    queryFn: ({ signal }) => api.get<InstallmentRow[]>(`/agents/${id}/installments`, { signal }),
  })
}

export function useAgentDocuments(id: string) {
  return useQuery({
    queryKey: agentKeys.tab(id, 'documents'),
    queryFn: ({ signal }) => api.get<AgentDocuments>(`/agents/${id}/documents`, { signal }),
  })
}

export function useAgentCommissions(id: string) {
  return useQuery({
    queryKey: agentKeys.tab(id, 'commissions'),
    queryFn: ({ signal }) => api.get<StaffCommissions>(`/agents/${id}/commissions`, { signal }),
  })
}

export function useAgentReport(id: string) {
  return useQuery({
    queryKey: agentKeys.tab(id, 'report'),
    queryFn: ({ signal }) => api.get<AgentReport>(`/agents/${id}/report`, { signal }),
  })
}

/** After any change, refresh every agents query: counts on the list and profile depend on it. */
function useInvalidateAgents() {
  const client = useQueryClient()
  return () => client.invalidateQueries({ queryKey: agentKeys.all })
}

/**
 * Receipt reviews and commission payments also show on the student's page (receipt and commission
 * status), the dashboard's decisions and the sidebar badges, so refresh those with the agents.
 * (Plain keys rather than studentKeys: students/api imports this module.)
 */
function useInvalidateMoney() {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: agentKeys.all }),
      client.invalidateQueries({ queryKey: ['students'] }),
      client.invalidateQueries({ queryKey: ['dashboard'] }),
      client.invalidateQueries({ queryKey: ['treasury'] }),
      client.invalidateQueries({ queryKey: ['nav-counts'] }),
    ])
}

export function useSaveAgent(id?: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: (body: SaveAgentRequest) =>
      id ? api.put<AgentProfile>(`/agents/${id}`, body) : api.post<AgentProfile>('/agents', body),
    onSuccess: invalidate,
  })
}

/** Adds someone who works for the agent, or edits them when they have an id. */
export function useSaveContact(agentId: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: ({ id, ...body }: Omit<AgentContact, 'id'> & { id?: string }) =>
      id ? api.put<void>(`/agents/${agentId}/contacts/${id}`, body) : api.post<void>(`/agents/${agentId}/contacts`, body),
    onSuccess: invalidate,
  })
}

/** A university's programs in the catalog, narrowed by a search when there are more than a page of them. */
export function useUniversityPrograms(universityId: string, search: string, enabled: boolean) {
  const params = new URLSearchParams({ university: universityId, page: '1' })
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    enabled: enabled && universityId !== '',
    queryKey: ['programs', 'of', universityId, search.trim()],
    queryFn: ({ signal }) => api.get<ProgramPage>(`/programs?${params}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useAgentRates(agentId: string, enabled: boolean) {
  return useQuery({
    enabled,
    queryKey: [...agentKeys.all, 'rates', agentId],
    queryFn: ({ signal }) => api.get<AgentRate[]>(`/agents/${agentId}/rates`, { signal }),
  })
}

/** Adds a line to the agent's commission table, or edits it when it has an id. */
export function useSaveRate(agentId: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: ({ id, ...body }: SaveAgentRate) =>
      id ? api.put<AgentRate[]>(`/agents/${agentId}/rates/${id}`, body) : api.post<AgentRate[]>(`/agents/${agentId}/rates`, body),
    onSuccess: invalidate,
  })
}

export function useRemoveRate(agentId: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: (id: string) => api.delete<AgentRate[]>(`/agents/${agentId}/rates/${id}`),
    onSuccess: invalidate,
  })
}

/** What the agent's table would give for a registration that isn't made yet. Null when no line covers it. */
export function useRateMatch(agentId: string | undefined, universityId: string, program: string, on: string, enabled: boolean) {
  const params = new URLSearchParams({ universityId, on })
  if (program.trim()) params.set('program', program.trim())
  return useQuery({
    enabled: enabled && !!agentId && !!universityId && !!on,
    queryKey: [...agentKeys.all, 'rates', agentId, 'match', params.toString()],
    queryFn: async ({ signal }) => (await api.get<AgreedShare | undefined>(`/agents/${agentId}/rates/match?${params}`, { signal })) ?? null,
  })
}

export function useRemoveContact(agentId: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`/agents/${agentId}/contacts/${id}`),
    onSuccess: invalidate,
  })
}

export function useSetAgentStatus(id: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: (action: 'suspend' | 'activate') => api.post<void>(`/agents/${id}/${action}`),
    onSuccess: invalidate,
  })
}

export function useReviewReceipt() {
  const invalidate = useInvalidateMoney()
  return useMutation({
    mutationFn: (input: { receiptId: string; action: 'confirm' } | { receiptId: string; action: 'reject'; reason: string }) =>
      input.action === 'confirm'
        ? api.post<InstallmentRow>(`/receipts/${input.receiptId}/confirm`)
        : api.post<InstallmentRow>(`/receipts/${input.receiptId}/reject`, { reason: input.reason }),
    onSettled: invalidate,
  })
}

/** Accounting asks for the payout of what the agent is owed (R05-01). */
export function useRequestPayout(id: string) {
  const invalidate = useInvalidateMoney()
  return useMutation({
    mutationFn: () => api.post<PayoutResult>(`/agents/${id}/commissions/request-payout`, {}),
    onSuccess: invalidate,
  })
}

/** Accounting takes back the payouts it asked for, before the CEO approved them: the shares are owed again. */
export function useWithdrawPayout(id: string) {
  const invalidate = useInvalidateMoney()
  return useMutation({
    mutationFn: () => api.post<PayoutResult>(`/agents/${id}/commissions/withdraw-payout`, {}),
    onSuccess: invalidate,
  })
}

/** The CEO approves the payouts accounting asked for: they are paid out of the treasury. */
export function useApprovePayout(id: string) {
  const invalidate = useInvalidateMoney()
  return useMutation({
    mutationFn: (body: ApprovePayout) => api.post<PayoutResult>(`/agents/${id}/commissions/approve-payout`, body),
    onSuccess: invalidate,
  })
}

/** Accounting approves a share the agent's account owner entered. */
export function useApproveShare() {
  const invalidate = useInvalidateMoney()
  return useMutation({
    mutationFn: (enrollmentId: string) => api.post<unknown>(`/enrollments/${enrollmentId}/commission/approve`),
    onSuccess: invalidate,
  })
}

export function useUploadAgentDocument(id: string) {
  const invalidate = useInvalidateAgents()
  return useMutation({
    mutationFn: (form: FormData) => api.upload<AgentDocumentRow>(`/agents/${id}/documents`, form),
    onSuccess: invalidate,
  })
}

/** Link that opens a stored file (receipt, document) in a new tab. */
export function fileUrl(fileId: string, download = false): string {
  return `/api/files/${fileId}${download ? '?download=true' : ''}`
}

// ---- Account owners and transfers (R03-04) ----

/** Employees who can own an agent's account. */
export function useOwnerOptions(enabled: boolean) {
  return useQuery({
    queryKey: ['agents', 'owners'],
    queryFn: ({ signal }) => api.get<OwnerOption[]>('/agents/owners', { signal }),
    enabled,
    staleTime: 60_000,
  })
}

export function useRequestTransfer(agentId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: { toOwnerId: string; reason: string; appliesFromYear: number }) =>
      api.post<AgentProfile>(`/agents/${agentId}/transfers`, body),
    onSuccess: (profile) => {
      client.setQueryData(agentKeys.detail(agentId), profile)
      return client.invalidateQueries({ queryKey: agentKeys.all })
    },
  })
}

/** Transfers waiting for the deputy (or CEO). */
export function usePendingTransfers(enabled: boolean) {
  return useQuery({
    queryKey: ['agents', 'transfers'],
    queryFn: ({ signal }) => api.get<AgentTransferRow[]>('/agent-transfers', { signal }),
    enabled,
  })
}

export function useReviewTransfer(agentId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ id, approve, note }: { id: string; approve: boolean; note: string | null }) =>
      api.post<AgentProfile>(`/agent-transfers/${id}/${approve ? 'approve' : 'reject'}`, { note }),
    onSuccess: (profile) => {
      client.setQueryData(agentKeys.detail(agentId), profile)
      return client.invalidateQueries({ queryKey: agentKeys.all })
    },
  })
}
