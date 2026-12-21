import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { ProgramPage } from '../programs/types'
import type {
  ApplicationDetail,
  ApplicationRow,
  ApplicationsPage,
  ApplicationStage,
  ApplyToPrograms,
  IntakeTerm,
  PortalSaveStudent,
  PortalStudentProfile,
  PortalStudentRow,
  StudentFile,
  StudentFileKind,
  VisaStatus,
} from './types'

export const applicationKeys = {
  all: ['applications'] as const,
  list: (stage: ApplicationStage | 'open', search: string, page: number) => ['applications', 'list', stage, search, page] as const,
  detail: (id: string) => ['applications', id] as const,
  portalStudents: ['portal', 'students'] as const,
  portalStudent: (id: string) => ['portal', 'students', id] as const,
  portalApplication: (id: string) => ['portal', 'applications', id] as const,
}

/** Everything that shows students, applications or registrations refreshes together. */
function useRefresh() {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: applicationKeys.all }),
      client.invalidateQueries({ queryKey: ['students'] }),
      client.invalidateQueries({ queryKey: ['portal'] }),
    ])
}

// ---- Staff ----

export function useApplications(stage: ApplicationStage | 'open', search: string, page: number) {
  const params = new URLSearchParams({ page: String(page) })
  if (stage !== 'open') params.set('stage', stage)
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    queryKey: applicationKeys.list(stage, search.trim(), page),
    queryFn: ({ signal }) => api.get<ApplicationsPage>(`/applications?${params}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useApplication(id: string) {
  return useQuery({
    queryKey: applicationKeys.detail(id),
    queryFn: ({ signal }) => api.get<ApplicationDetail>(`/applications/${id}`, { signal }),
  })
}

/** `base` is `/students/{id}` for staff, `/portal/students/{id}` for agents. */
export function useApply(base: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: ApplyToPrograms) => api.post<ApplicationRow[]>(`${base}/applications/batch`, body),
    onSuccess: refresh,
  })
}

export function useRemoveStudentFile(base: string) {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (fileId: string) => api.delete<void>(`${base}/files/${fileId}`), onSuccess: refresh })
}

export function useUploadStudentFile(base: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ kind, file }: { kind: StudentFileKind; file: File }) => {
      const form = new FormData()
      form.set('kind', kind)
      form.set('file', file)
      return api.upload<StudentFile>(`${base}/files`, form)
    },
    onSuccess: refresh,
  })
}

export function useMoveApplication(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: { stage: ApplicationStage; note: string; offerExpiresOn: string; file: File | null }) => {
      const form = new FormData()
      form.set('stage', input.stage)
      if (input.note.trim()) form.set('note', input.note.trim())
      if (input.offerExpiresOn) form.set('offerExpiresOn', input.offerExpiresOn)
      if (input.file) form.set('file', input.file)
      return api.upload<ApplicationDetail>(`/applications/${id}/stage`, form)
    },
    onSuccess: refresh,
  })
}

export function useUpdateApplication(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { programId: string; intakeYear: number; intakeTerm: IntakeTerm; fee: number }) =>
      api.put<ApplicationDetail>(`/applications/${id}`, body),
    onSuccess: refresh,
  })
}

export function useSetVisa(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { status: VisaStatus; note: string | null }) => api.put<ApplicationDetail>(`/applications/${id}/visa`, body),
    onSuccess: refresh,
  })
}

export function useCancelApplication(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: { reason: string; notes: string | null }) => api.post<ApplicationDetail>(`/applications/${id}/cancel`, body),
    onSuccess: refresh,
  })
}

/** Programs matching a search, for picking the one to apply to. */
export function useProgramSearch(search: string, enabled: boolean) {
  const params = new URLSearchParams({ page: '1' })
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    queryKey: ['programs', 'pick', search.trim()],
    queryFn: ({ signal }) => api.get<ProgramPage>(`/programs?${params}`, { signal }),
    placeholderData: keepPreviousData,
    enabled,
  })
}

// ---- Agent portal ----

export function usePortalStudents() {
  return useQuery({
    queryKey: applicationKeys.portalStudents,
    queryFn: ({ signal }) => api.get<PortalStudentRow[]>('/portal/students', { signal }),
  })
}

export function usePortalStudent(id: string) {
  return useQuery({
    enabled: id !== '',
    queryKey: applicationKeys.portalStudent(id),
    queryFn: ({ signal }) => api.get<PortalStudentProfile>(`/portal/students/${id}`, { signal }),
  })
}

export function useSavePortalStudent(id?: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: PortalSaveStudent) =>
      id ? api.put<PortalStudentProfile>(`/portal/students/${id}`, body) : api.post<PortalStudentProfile>('/portal/students', body),
    onSuccess: refresh,
  })
}

export function usePortalApplications() {
  return useQuery({
    queryKey: ['portal', 'applications'],
    queryFn: ({ signal }) => api.get<ApplicationRow[]>('/portal/applications', { signal }),
  })
}

export function usePortalApplication(id: string) {
  return useQuery({
    queryKey: applicationKeys.portalApplication(id),
    queryFn: ({ signal }) => api.get<ApplicationDetail>(`/portal/applications/${id}`, { signal }),
  })
}

/** The agent's steps: the bank receipt, the student certificate, or sending it back after missing papers. */
export function usePortalApplicationStep(id: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: { step: 'receipt' | 'certificate'; file: File } | { step: 'resubmit'; note: string }) => {
      if (input.step === 'resubmit')
        return api.post<ApplicationDetail>(`/portal/applications/${id}/resubmit`, { note: input.note.trim() || null })
      const form = new FormData()
      form.set('file', input.file)
      return api.upload<ApplicationDetail>(`/portal/applications/${id}/${input.step}`, form)
    },
    onSuccess: refresh,
  })
}
