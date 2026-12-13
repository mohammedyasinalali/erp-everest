import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import { todayIso } from '../lib/format'
import type { ProgramFilter, ProgramFilterOptions, ProgramPage, ProgramRow, SaveProgram, Tri } from './types'

const triParam = (tri: Tri) => (tri === 'yes' ? 'true' : tri === 'no' ? 'false' : null)

/** The filter as query parameters, in the order the API documents them. Empty parts are left out. */
export function programsQuery(filter: ProgramFilter): URLSearchParams {
  const params = new URLSearchParams()
  for (const key of ['degree', 'language', 'university', 'major', 'country', 'city', 'status'] as const) {
    for (const value of filter[key]) params.append(key, value)
  }
  if (filter.priceFrom.trim() || filter.priceTo.trim()) {
    params.set('currency', filter.currency)
    if (filter.priceFrom.trim()) params.set('priceFrom', filter.priceFrom.trim())
    if (filter.priceTo.trim()) params.set('priceTo', filter.priceTo.trim())
  }
  for (const key of ['thesis', 'distance', 'evening'] as const) {
    const value = triParam(filter[key])
    if (value) params.set(key, value)
  }
  if (filter.search.trim()) params.set('search', filter.search.trim())
  return params
}

export const programKeys = {
  all: ['programs'] as const,
  list: (query: string) => ['programs', 'list', query] as const,
  options: ['programs', 'options'] as const,
}

export function usePrograms(filter: ProgramFilter, page: number) {
  const params = programsQuery(filter)
  params.set('page', String(page))
  const query = params.toString()
  return useQuery({
    queryKey: programKeys.list(query),
    queryFn: ({ signal }) => api.get<ProgramPage>(`/programs?${query}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useProgramFilterOptions() {
  return useQuery({
    queryKey: programKeys.options,
    queryFn: ({ signal }) => api.get<ProgramFilterOptions>('/programs/filters', { signal }),
    staleTime: 5 * 60_000,
  })
}

export function pdfPath(filter: ProgramFilter, lang: string): string {
  const params = programsQuery(filter)
  params.set('lang', lang)
  return `/programs/pdf?${params}`
}

/** Fetches the PDF and hands it to the browser as a download. Throws ApiError (e.g. too_many_rows). */
export async function downloadPdf(filter: ProgramFilter, lang: string): Promise<void> {
  const blob = await api.blob(pdfPath(filter, lang))
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  // Istanbul's date, not UTC's (a day behind between midnight and 03:00 there).
  link.download = `everest-programs-${todayIso()}.pdf`
  document.body.append(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function useRefresh() {
  const client = useQueryClient()
  return () => Promise.all([
    client.invalidateQueries({ queryKey: programKeys.all }),
    client.invalidateQueries({ queryKey: ['universities'] }),
  ])
}

export function useSaveProgram(id?: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: SaveProgram) => (id ? api.put<ProgramRow>(`/programs/${id}`, body) : api.post<ProgramRow>('/programs', body)),
    onSuccess: refresh,
  })
}

export function useDeleteProgram() {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (id: string) => api.delete<void>(`/programs/${id}`), onSuccess: refresh })
}

export interface ImportPreviewRow {
  row: number
  action: 'new' | 'update' | 'unchanged' | 'error'
  university: string | null
  program: string | null
  changes: string[]
  error: string | null
}

export interface ImportPreview {
  rows: ImportPreviewRow[]
  new: number
  updated: number
  unchanged: number
  errors: number
  newUniversities: string[]
}

export interface ImportResult {
  created: number
  updated: number
  skipped: number
}

function fileForm(file: File) {
  const form = new FormData()
  form.set('file', file)
  return form
}

export function usePreviewImport() {
  return useMutation({ mutationFn: (file: File) => api.upload<ImportPreview>('/programs/import/preview', fileForm(file)) })
}

export function useApplyImport() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (file: File) => api.upload<ImportResult>('/programs/import', fileForm(file)),
    onSuccess: refresh,
  })
}

export const templateUrl = '/api/programs/template.xlsx'
export const universityLogoUrl = (id: string) => `/api/universities/${id}/logo`
