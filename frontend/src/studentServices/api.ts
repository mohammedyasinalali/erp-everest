import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type {
  AdvanceCash,
  DocumentRow,
  FundingRow,
  SaveDocument,
  SaveFunding,
  SaveService,
  ServiceRow,
  ServiceStatus,
  ServiceWorklist,
  StudentFundingView,
  StudentServicesView,
} from './types'

export const serviceKeys = {
  all: ['student-services'] as const,
  ofStudent: (id: string) => ['student-services', 'student', id] as const,
  worklist: (mine: boolean) => ['student-services', 'worklist', mine] as const,
  funding: (id: string) => ['student-services', 'funding', id] as const,
}

export function useStudentServices(studentId: string) {
  return useQuery({
    queryKey: serviceKeys.ofStudent(studentId),
    queryFn: ({ signal }) => api.get<StudentServicesView>(`/students/${studentId}/services`, { signal }),
  })
}

export function useServiceWorklist(mine: boolean) {
  return useQuery({
    queryKey: serviceKeys.worklist(mine),
    queryFn: ({ signal }) => api.get<ServiceWorklist>(`/student-services${mine ? '?mine=true' : ''}`, { signal }),
  })
}

function useServiceMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: serviceKeys.all })
      // A charged service is owed by the student, and services count in the profit figures.
      void client.invalidateQueries({ queryKey: ['treasury'] })
      void client.invalidateQueries({ queryKey: ['reports'] })
    },
  })
}

export const useAddService = (studentId: string) =>
  useServiceMutation((body: SaveService) => api.post<ServiceRow>(`/students/${studentId}/services`, body))

export const useUpdateService = () =>
  useServiceMutation(({ id, ...body }: SaveService & { id: string }) => api.put<ServiceRow>(`/student-services/${id}`, body))

export const useMoveService = () =>
  useServiceMutation(({ id, status }: { id: string; status: ServiceStatus }) =>
    api.post<ServiceRow>(`/student-services/${id}/status`, { status }),
  )

export const useCancelService = () =>
  useServiceMutation(({ id, reason }: { id: string; reason: string }) => api.post<ServiceRow>(`/student-services/${id}/cancel`, { reason }))

export const useAddDocument = (studentId: string) =>
  useServiceMutation((body: SaveDocument) => api.post<DocumentRow>(`/students/${studentId}/documents`, body))

export const useGiveBackDocument = () =>
  useServiceMutation(({ id, on }: { id: string; on: string | null }) => api.post<DocumentRow>(`/document-custody/${id}/return`, { on }))

/** How each installment is covered: the student, the approved cashback, Everest's advance and the university's rest (R02-04). */
export function useStudentFunding(studentId: string) {
  return useQuery({
    queryKey: serviceKeys.funding(studentId),
    queryFn: ({ signal }) => api.get<StudentFundingView>(`/students/${studentId}/funding`, { signal }),
  })
}

export const useSaveFunding = () =>
  useServiceMutation(({ installmentId, ...body }: SaveFunding & { installmentId: string }) =>
    api.put<FundingRow>(`/installments/${installmentId}/funding`, body),
  )

export function useAdvanceCash(installmentId: string, enabled: boolean) {
  return useQuery({
    queryKey: [...serviceKeys.all, 'advance-cash', installmentId] as const,
    queryFn: ({ signal }) => api.get<AdvanceCash>(`/installments/${installmentId}/funding/cash`, { signal }),
    enabled,
  })
}

export const useRemoveFunding = () =>
  useServiceMutation((installmentId: string) => api.delete<void>(`/installments/${installmentId}/funding`))

export const useAttachAgreement = () =>
  useServiceMutation(({ installmentId, file }: { installmentId: string; file: File }) => {
    const form = new FormData()
    form.append('file', file)
    return api.upload<FundingRow>(`/installments/${installmentId}/funding/agreement`, form)
  })
