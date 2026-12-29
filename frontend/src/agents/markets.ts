import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'

/** A market of the company (R03-02), named in each of the app's languages. */
export interface MarketRef {
  id: string
  nameAr: string
  nameEn: string
  nameTr: string
}

export interface Market extends MarketRef {
  isActive: boolean
  isFounder: boolean
  /** The user may put an agent in it. */
  canAddAgents: boolean
  /** For the management only. */
  agents: number | null
  employees: number | null
}

export interface SaveMarket {
  nameAr: string
  nameEn: string
  nameTr: string
  isActive: boolean
}

const marketsKey = ['markets'] as const

export function marketName(market: MarketRef, lang: string): string {
  return lang === 'ar' ? market.nameAr : lang === 'tr' ? market.nameTr : market.nameEn
}

/** The user's own markets; every one of them for the management. */
export function useMarkets({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({ queryKey: marketsKey, queryFn: ({ signal }) => api.get<Market[]>('/markets', { signal }), enabled })
}

export function useSaveMarket(id?: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: SaveMarket) => (id ? api.put<Market>(`/markets/${id}`, body) : api.post<Market>('/markets', body)),
    // The new name shows on agents and accounts too.
    onSuccess: () =>
      Promise.all([marketsKey, ['agents'], ['users']].map((queryKey) => client.invalidateQueries({ queryKey }))),
  })
}
