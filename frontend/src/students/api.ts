import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { agentKeys } from '../agents/api'
import { api } from '../lib/api'
import type { Currency, Money } from '../lib/format'
import type {
  EnrollmentView,
  InstallmentInput,
  SaveStudentRequest,
  StudentListFilter,
  StudentListItem,
  StudentProfile,
  StudentsSummary,
  University,
} from './types'

export const studentKeys = {
  all: ['students'] as const,
  list: (filter: StudentListFilter, search: string) => ['students', 'list', filter, search] as const,
  summary: ['students', 'summary'] as const,
  detail: (id: string) => ['students', id] as const,
  universities: ['universities'] as const,
}

/** `enabled: false` holds the request back (e.g. until a dialog that picks a student opens). */
export function useStudents(filter: StudentListFilter, search: string, { enabled = true }: { enabled?: boolean } = {}) {
  const params = new URLSearchParams({ filter })
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    queryKey: studentKeys.list(filter, search.trim()),
    queryFn: ({ signal }) => api.get<StudentListItem[]>(`/students?${params}`, { signal }),
    placeholderData: (previous) => previous,
    enabled,
  })
}

export function useStudentsSummary() {
  return useQuery({
    queryKey: studentKeys.summary,
    queryFn: ({ signal }) => api.get<StudentsSummary>('/students/summary', { signal }),
  })
}

export function useStudent(id: string) {
  return useQuery({
    enabled: id !== '',
    queryKey: studentKeys.detail(id),
    queryFn: ({ signal }) => api.get<StudentProfile>(`/students/${id}`, { signal }),
  })
}

export function useUniversities() {
  return useQuery({
    queryKey: studentKeys.universities,
    queryFn: ({ signal }) => api.get<University[]>('/universities', { signal }),
  })
}

/**
 * Students, agents (their counts and installments include these students), the dashboard, the
 * sidebar badges (missing receipts, receipts to review) and universities (student counts) all
 * change together.
 */
function useRefresh() {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: studentKeys.all }),
      client.invalidateQueries({ queryKey: agentKeys.all }),
      client.invalidateQueries({ queryKey: studentKeys.universities }),
      client.invalidateQueries({ queryKey: ['dashboard'] }),
      client.invalidateQueries({ queryKey: ['nav-counts'] }),
    ])
}

export function useSaveStudent(id?: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: SaveStudentRequest) =>
      id ? api.put<StudentProfile>(`/students/${id}`, body) : api.post<StudentProfile>('/students', body),
    onSuccess: refresh,
  })
}

/** Gives the student to an employee, or to nobody. */
export function useSetResponsible(studentId: string) {
  const client = useQueryClient()
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (userId: string | null) => api.put<void>(`/students/${studentId}/responsible`, { userId }),
    // Whoever gives away a student they only saw as theirs stops seeing them: the page then says so by itself.
    onSuccess: () => Promise.all([refresh(), client.invalidateQueries({ queryKey: ['applications'] })]),
  })
}

export function useDeleteStudent() {
  const client = useQueryClient()
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`/students/${id}`),
    // Drop the deleted student's profile rather than refetch it: the refetch would 404 and swap
    // the page for "not found" before the caller gets to navigate away.
    onSuccess: (_, id) => {
      client.removeQueries({ queryKey: studentKeys.detail(id), exact: true })
      return refresh()
    },
  })
}

export interface CreateEnrollment {
  universityId: string
  program: string | null
  enrolledOn: string
  installments: InstallmentInput[]
  commission: Money | null
  /** Why the share isn't what the agent's commission table gives. */
  commissionReason?: string | null
}

export function useAddEnrollment(studentId: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: CreateEnrollment) => api.post<EnrollmentView>(`/students/${studentId}/enrollments`, body),
    onSuccess: refresh,
  })
}

export function useUpdateEnrollment() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, ...body }: { id: string; universityId: string; program: string | null; enrolledOn: string }) =>
      api.put<EnrollmentView>(`/enrollments/${id}`, body),
    onSuccess: refresh,
  })
}

export function useDeleteEnrollment() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`/enrollments/${id}`),
    onSuccess: refresh,
  })
}

/** The documented cancellation of a registration added by hand: kept as it was, counted nowhere. */
export function useCancelEnrollment() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => api.post<EnrollmentView>(`/enrollments/${id}/cancel`, { reason }),
    onSuccess: refresh,
  })
}

export function useSetCommission() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ enrollmentId, amount, reason }: { enrollmentId: string; amount: Money | null; reason?: string | null }) =>
      api.put<EnrollmentView>(`/enrollments/${enrollmentId}/commission`, { amount, reason: reason ?? null }),
    onSuccess: refresh,
  })
}

/** Add an installment to an enrollment, or change one (when `installmentId` is given). */
export function useSaveInstallment() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ enrollmentId, installmentId, ...body }: InstallmentInput & { enrollmentId: string; installmentId?: string }) =>
      installmentId
        ? api.put<EnrollmentView>(`/installments/${installmentId}`, body)
        : api.post<EnrollmentView>(`/enrollments/${enrollmentId}/installments`, body),
    onSuccess: refresh,
  })
}

export function useDeleteInstallment() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (id: string) => api.delete<EnrollmentView>(`/installments/${id}`),
    onSuccess: refresh,
  })
}

export function useRecordPayment() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: { installmentId: string; paidOn: string; amount: number; currency: Currency; file: File }) => {
      const form = new FormData()
      form.set('paidOn', input.paidOn)
      form.set('amount', String(input.amount))
      form.set('currency', input.currency)
      form.set('file', input.file)
      return api.upload<EnrollmentView>(`/installments/${input.installmentId}/payment`, form)
    },
    onSuccess: refresh,
  })
}

/** Confirm or reject a receipt an agent uploaded, from the student's page. */
export function useReviewStudentReceipt() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: { receiptId: string; action: 'confirm' } | { receiptId: string; action: 'reject'; reason: string }) =>
      input.action === 'confirm'
        ? api.post<unknown>(`/receipts/${input.receiptId}/confirm`)
        : api.post<unknown>(`/receipts/${input.receiptId}/reject`, { reason: input.reason }),
    onSettled: refresh,
  })
}

export function useSaveUniversity(id?: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { name: string; country: string; city: string | null; protectionDays?: number | null }) =>
      id ? api.put<University>(`/universities/${id}`, body) : api.post<University>('/universities', body),
    onSuccess: refresh,
  })
}

/** "2026-09-15" plus n months, keeping the day where the month allows (31 Jan + 1 → 28 Feb). */
export function addMonths(iso: string, months: number): string {
  const [y, m, d] = iso.split('-').map(Number)
  const target = new Date(Date.UTC(y, m - 1 + months, 1))
  const lastDay = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate()
  target.setUTCDate(Math.min(d, lastDay))
  return target.toISOString().slice(0, 10)
}

/** An installment plan: `count` equal payments, every `everyMonths` months from `firstDueOn`. */
export function buildPlan(count: number, amount: number, currency: Currency, firstDueOn: string, everyMonths: number): InstallmentInput[] {
  return Array.from({ length: count }, (_, i) => ({ amount, currency, dueOn: addMonths(firstDueOn, i * everyMonths) }))
}
