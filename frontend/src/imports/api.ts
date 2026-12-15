import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'

export type ImportOutcome = 'New' | 'Matched' | 'AlreadyImported' | 'Review'

export interface ImportRowView {
  row: number
  legacyCode: string | null
  name: string | null
  passport: string | null
  nationality: string | null
  birthDate: string | null
  outcome: ImportOutcome
  reason: string | null
  studentCode: string | null
}

export interface ImportBatchRow {
  id: string
  kind: 'Students'
  fileName: string
  sheet: string
  importedBy: string | null
  importedAt: string
  created: number
  matched: number
  alreadyImported: number
  review: number
}

export interface ImportPreview {
  fileName: string
  sheet: string
  new: number
  matched: number
  alreadyImported: number
  review: number
  importedBefore: ImportBatchRow | null
  rows: ImportRowView[]
}

export interface ReviewRowView {
  row: number
  legacyCode: string | null
  reason: string
  values: Record<string, string>
}

export interface ImportBatchDetail {
  batch: ImportBatchRow
  reviewRows: ReviewRowView[]
}

function fileForm(file: File) {
  const form = new FormData()
  form.append('file', file)
  return form
}

export function useImports() {
  return useQuery({ queryKey: ['imports'], queryFn: ({ signal }) => api.get<ImportBatchRow[]>('/imports', { signal }) })
}

export function useImportBatch(id: string | null) {
  return useQuery({
    queryKey: ['imports', id],
    queryFn: ({ signal }) => api.get<ImportBatchDetail>(`/imports/${id}`, { signal }),
    enabled: id !== null,
  })
}

export function usePreviewStudents() {
  return useMutation({ mutationFn: (file: File) => api.upload<ImportPreview>('/imports/students/preview', fileForm(file)) })
}

export function useImportStudents() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (file: File) => api.upload<ImportBatchDetail>('/imports/students', fileForm(file)),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['imports'] })
      void client.invalidateQueries({ queryKey: ['students'] })
    },
  })
}
