import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError } from '../lib/api'
import type { DocumentCategory, DocumentDetails, DocumentFilters, DocumentPageResult, DocumentSource, PartyOption } from './types'

const keys = { all: ['documents'] as const }

export function documentPath(source: DocumentSource, id: string): string {
  return source === 'agent' ? `/documents/agent/${id}` : `/documents/${id}`
}

export function useDocuments(filters: DocumentFilters) {
  const params = new URLSearchParams({ page: String(filters.page) })
  if (filters.category) params.set('category', filters.category)
  if (filters.state) params.set('state', filters.state)
  if (filters.search.trim()) params.set('search', filters.search.trim())
  if (filters.archived) params.set('archived', 'true')
  const query = params.toString()
  return useQuery({
    queryKey: [...keys.all, 'list', query],
    queryFn: ({ signal }) => api.get<DocumentPageResult>(`/documents?${query}`, { signal }),
    placeholderData: (previous) => previous,
  })
}

export function useDocument(source: DocumentSource, id: string) {
  return useQuery({
    queryKey: [...keys.all, source, id],
    queryFn: ({ signal }) => api.get<DocumentDetails>(documentPath(source, id), { signal }),
  })
}

export function useParties(category: DocumentCategory, enabled: boolean) {
  return useQuery({
    queryKey: [...keys.all, 'parties', category],
    queryFn: ({ signal }) => api.get<PartyOption[]>(`/documents/parties?category=${category}`, { signal }),
    enabled,
  })
}

/**
 * A change to a document that someone else archived meanwhile: admins get 409 document_archived,
 * everyone else 404 (archived documents are hidden from them).
 */
export function isGoneError(err: unknown): boolean {
  return err instanceof ApiError && (err.status === 404 || (err.status === 409 && err.code === 'document_archived'))
}

/** Any change can move a document in the list, the dashboard and (for contracts) the agent's record. */
function useDocumentMutation<TInput, TResult>(send: (input: TInput) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: send,
    onSuccess: () =>
      Promise.all([
        client.invalidateQueries({ queryKey: keys.all }),
        client.invalidateQueries({ queryKey: ['dashboard'] }),
        client.invalidateQueries({ queryKey: ['agents'] }),
      ]),
  })
}

export function useUploadDocument() {
  return useDocumentMutation((form: FormData) => api.upload<DocumentDetails>('/documents', form))
}

export function useUploadVersion(id: string) {
  return useDocumentMutation((form: FormData) => api.upload<DocumentDetails>(`/documents/${id}/versions`, form))
}

export function useEditDocument(id: string) {
  return useDocumentMutation((body: { fileId: string; title: string; startsOn: string; endsOn: string | null }) =>
    api.put<DocumentDetails>(`/documents/${id}`, body),
  )
}

export function useArchiveDocument(id: string) {
  return useDocumentMutation((reason: string) => api.post<void>(`/documents/${id}/archive`, { reason }))
}

export function useRestoreDocument(id: string) {
  return useDocumentMutation(() => api.post<void>(`/documents/${id}/restore`))
}
