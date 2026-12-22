import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { ExtraPermissionRow, GrantOptions } from './types'

const keys = { all: ['extra-permissions'] as const, list: ['extra-permissions', 'list'] as const, options: ['extra-permissions', 'options'] as const }

export function useExtraPermissions() {
  return useQuery({ queryKey: keys.list, queryFn: ({ signal }) => api.get<ExtraPermissionRow[]>('/extra-permissions', { signal }) })
}

export function useGrantOptions({ enabled }: { enabled: boolean }) {
  return useQuery({ queryKey: keys.options, enabled, queryFn: ({ signal }) => api.get<GrantOptions>('/extra-permissions/options', { signal }) })
}

export function useGrantPermissions() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: { userId: string; permissions: string[] }) => api.post<ExtraPermissionRow[]>('/extra-permissions', body),
    onSettled: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}

export function useRevokePermission() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.post<void>(`/extra-permissions/${id}/revoke`),
    onSettled: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}
