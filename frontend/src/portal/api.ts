import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type {
  AgentDocumentRow,
  AgentDocuments,
  AgentReport,
  CommissionRow,
  InstallmentRow,
} from '../agents/types'
import { api } from '../lib/api'
import type { Money } from '../lib/format'

export interface PortalSummary {
  fullName: string
  city: string
  missingReceipts: number
  pendingReview: number
  dueCommissionCount: number
  commissionsDue: Money[]
  studentCount: number
  newStudentsThisMonth: number
  missingDocuments: number
}

export interface PortalCommissions {
  due: Money[]
  dueCount: number
  paidSinceStart: Money[]
  lastPaidOn: string | null
  lastPayment: Money[]
  rows: CommissionRow[]
}

const keys = {
  all: ['portal'] as const,
  summary: ['portal', 'summary'] as const,
  installments: ['portal', 'installments'] as const,
  documents: ['portal', 'documents'] as const,
  commissions: ['portal', 'commissions'] as const,
  report: ['portal', 'report'] as const,
}

export function usePortalSummary() {
  return useQuery({ queryKey: keys.summary, queryFn: ({ signal }) => api.get<PortalSummary>('/portal/summary', { signal }) })
}

export function usePortalInstallments() {
  return useQuery({
    queryKey: keys.installments,
    queryFn: ({ signal }) => api.get<InstallmentRow[]>('/portal/installments', { signal }),
  })
}

export function usePortalDocuments() {
  return useQuery({ queryKey: keys.documents, queryFn: ({ signal }) => api.get<AgentDocuments>('/portal/documents', { signal }) })
}

export function usePortalCommissions() {
  return useQuery({
    queryKey: keys.commissions,
    queryFn: ({ signal }) => api.get<PortalCommissions>('/portal/commissions', { signal }),
  })
}

export function usePortalReport() {
  return useQuery({ queryKey: keys.report, queryFn: ({ signal }) => api.get<AgentReport>('/portal/report', { signal }) })
}

export interface ReceiptUpload {
  installmentId: string
  paidOn: string
  amount: number
  currency: Money['currency']
  file: File
}

export function useSubmitReceipt() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ installmentId, paidOn, amount, currency, file }: ReceiptUpload) => {
      const form = new FormData()
      form.append('paidOn', paidOn)
      form.append('amount', String(amount))
      form.append('currency', currency)
      form.append('file', file)
      return api.upload<InstallmentRow>(`/portal/installments/${installmentId}/receipt`, form)
    },
    onSettled: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}

export function useUploadPortalDocument() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (form: FormData) => api.upload<AgentDocumentRow>('/portal/documents', form),
    onSuccess: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}
