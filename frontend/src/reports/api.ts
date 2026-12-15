import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type { Currency } from '../lib/format'
import {
  filterQuery,
  type AlertPolicy,
  type AlertRow,
  type DailyReportRow,
  type DailyReportView,
  type DetailsPage,
  type ManagementSummary,
  type Metric,
  type PeriodFilter,
  type SaveSeason,
  type SeasonRow,
} from './types'

export function useManagement(filter: PeriodFilter) {
  const q = filterQuery(filter)
  return useQuery({
    queryKey: ['reports', 'management', q],
    queryFn: ({ signal }) => api.get<ManagementSummary>(`/reports/management?${q}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useDetails(metric: Metric, filter: PeriodFilter) {
  const q = filterQuery(filter)
  return useQuery({
    queryKey: ['reports', 'details', metric, q],
    queryFn: ({ signal }) => api.get<DetailsPage>(`/reports/management/${metric}?${q}`, { signal }),
  })
}

export function useSaveSeason() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id?: string; body: SaveSeason }) =>
      id ? api.put<SeasonRow>(`/reports/seasons/${id}`, body) : api.post<SeasonRow>('/reports/seasons', body),
    onSuccess: () => client.invalidateQueries({ queryKey: ['reports'] }),
  })
}

export function useDailyReports() {
  return useQuery({
    queryKey: ['reports', 'daily'],
    queryFn: ({ signal }) => api.get<DailyReportRow[]>('/reports/daily', { signal }),
  })
}

export function useDailyReport(date: string) {
  return useQuery({
    queryKey: ['reports', 'daily', date],
    queryFn: ({ signal }) => api.get<DailyReportView>(`/reports/daily/${date}`, { signal }),
  })
}

export function useMakeReport() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => api.post<DailyReportRow>('/reports/daily', {}),
    onSuccess: () => client.invalidateQueries({ queryKey: ['reports', 'daily'] }),
  })
}

export function useDeliverReport() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (date: string) => api.post<DailyReportRow>(`/reports/daily/${date}/deliver`, {}),
    onSuccess: () => client.invalidateQueries({ queryKey: ['reports', 'daily'] }),
  })
}

export function useAlerts() {
  return useQuery({ queryKey: ['reports', 'alerts'], queryFn: ({ signal }) => api.get<AlertRow[]>('/reports/alerts', { signal }) })
}

export function useAlertPolicy() {
  return useQuery({
    queryKey: ['reports', 'alert-policy'],
    queryFn: ({ signal }) => api.get<AlertPolicy>('/reports/alert-policy', { signal }),
  })
}

export function useSaveAlertPolicy() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (largeAmounts: Partial<Record<Currency, number>>) => api.put<AlertPolicy>('/reports/alert-policy', { largeAmounts }),
    onSuccess: (policy) => client.setQueryData(['reports', 'alert-policy'], policy),
  })
}
