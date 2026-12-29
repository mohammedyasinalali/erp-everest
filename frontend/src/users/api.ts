import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { MarketRef } from '../agents/markets'
import type { AgentStatus } from '../agents/types'
import type { Position, Role } from '../auth/types'
import { api } from '../lib/api'

export type Language = 'ar' | 'en' | 'tr'

export interface UserRow {
  id: string
  fullName: string
  email: string
  role: Role
  agentId: string | null
  agentName: string | null
  isActive: boolean
  lockedUntil: string | null
  mustChangePassword: boolean
  preferredLanguage: Language
  createdAt: string
  lastSignInAt: string | null
  position: Position | null
  twoFactorEnabled: boolean
  /** Whose agents and students they work with; null for the management and for agents, who aren't limited by market. */
  markets: MarketRef[] | null
}

export interface AvailableAgent {
  id: string
  fullName: string
  city: string
  status: AgentStatus
  /** Accounts the agent has already. */
  logins: number
}

export interface CreateUser {
  fullName: string
  email: string
  password: string
  /** Agent for an agent account; company accounts give their position instead. */
  role?: Role
  position?: Position
  agentId: string | null
  preferredLanguage: Language
  marketIds?: string[]
}

export interface UpdateUser {
  fullName: string
  email: string
  role?: Role
  position?: Position
  preferredLanguage: Language
  /** Left out, they stay as they are. */
  marketIds?: string[]
}

const keys = { all: ['users'] as const, list: ['users', 'list'] as const, agents: ['users', 'available-agents'] as const }

export function useUsers() {
  return useQuery({ queryKey: keys.list, queryFn: ({ signal }) => api.get<UserRow[]>('/users', { signal }) })
}

export function useAvailableAgents(enabled: boolean) {
  return useQuery({
    queryKey: keys.agents,
    queryFn: ({ signal }) => api.get<AvailableAgent[]>('/users/available-agents', { signal }),
    enabled,
  })
}

function useRefresh() {
  const client = useQueryClient()
  return () => {
    void client.invalidateQueries({ queryKey: keys.all })
    // An agent's profile shows its sign-ins, and the settings how many employees each market has.
    void client.invalidateQueries({ queryKey: ['agents'] })
    void client.invalidateQueries({ queryKey: ['markets'] })
  }
}

export function useCreateUser() {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (body: CreateUser) => api.post<UserRow>('/users', body), onSuccess: refresh })
}

export function useUpdateUser(id: string) {
  const refresh = useRefresh()
  return useMutation({ mutationFn: (body: UpdateUser) => api.put<UserRow>(`/users/${id}`, body), onSuccess: refresh })
}

export function useUserAction() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, action }: { id: string; action: 'activate' | 'deactivate' | 'unlock' | 'reset-two-factor' }) =>
      api.post<void>(`/users/${id}/${action}`),
    onSuccess: refresh,
  })
}

export function useResetPassword() {
  const refresh = useRefresh()
  return useMutation({
    mutationFn: ({ id, newPassword }: { id: string; newPassword: string }) =>
      api.post<void>(`/users/${id}/reset-password`, { newPassword }),
    onSuccess: refresh,
  })
}
