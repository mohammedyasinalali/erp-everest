import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { NamedRef } from '../students/types'
import type { SaveTask, TaskFilter, TaskRow, TasksSummary, TaskView } from './types'

const all = ['tasks'] as const

export function useTasks(view: TaskView, filter: TaskFilter, search: string) {
  const params = new URLSearchParams({ view, filter })
  if (search.trim()) params.set('search', search.trim())
  return useQuery({
    queryKey: ['tasks', 'list', params.toString()],
    queryFn: ({ signal }) => api.get<TaskRow[]>(`/tasks?${params}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useTasksSummary() {
  return useQuery({
    queryKey: ['tasks', 'summary'],
    queryFn: ({ signal }) => api.get<TasksSummary>('/tasks/summary', { signal }),
    refetchInterval: 60_000,
  })
}

export function useAssignees({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    queryKey: ['tasks', 'assignees'],
    queryFn: ({ signal }) => api.get<NamedRef[]>('/tasks/assignees', { signal }),
    enabled,
    staleTime: 5 * 60_000,
  })
}

/** Tasks feed the list, the summary card, the menu count and notifications. */
function useRefresh() {
  const client = useQueryClient()
  return () =>
    Promise.all([
      client.invalidateQueries({ queryKey: all }),
      client.invalidateQueries({ queryKey: ['nav-counts'] }),
    ])
}

export function useSaveTask(id?: string) {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (body: SaveTask) => (id ? api.put<TaskRow>(`/tasks/${id}`, body) : api.post<TaskRow>('/tasks', body)),
    onSuccess: refresh,
  })
}

export function useDeleteTask() {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (id: string) => api.delete<void>(`/tasks/${id}`), onSuccess: refresh })
}

export type TaskStep = 'complete' | 'approve' | 'reopen'

export function useTaskStep() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: (input: { id: string; step: TaskStep } | { id: string; step: 'return'; note: string }) =>
      input.step === 'return'
        ? api.post<TaskRow>(`/tasks/${input.id}/return`, { note: input.note })
        : api.post<TaskRow>(`/tasks/${input.id}/${input.step}`),
    onSettled: refresh,
  })
}
