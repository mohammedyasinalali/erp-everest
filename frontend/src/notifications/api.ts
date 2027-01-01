import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'

export type NotificationType =
  | 'ReceiptUploaded'
  | 'ReceiptConfirmed'
  | 'ReceiptRejected'
  | 'CommissionsPaid'
  | 'LeaveRequested'
  | 'LeaveApproved'
  | 'LeaveRejected'
  | 'PermissionsGranted'
  | 'ApplicationCancelled'
  | 'OfferApprovalNeeded'
  | 'OfferDecided'
  | 'PermissionsRevoked'
  | 'CertificateUploaded'
  | 'ApplicationRouteWithdrawn'
  | 'ApplicationRouteChanged'

export interface NotificationItem {
  id: string
  type: NotificationType
  data: Record<string, string>
  link: string | null
  createdAt: string
  isRead: boolean
}

export interface NotificationsResponse {
  unread: number
  items: NotificationItem[]
}

const key = ['notifications'] as const

/** Checked every minute (and when the tab gets focus), so new ones appear without reloading. */
export function useNotifications() {
  return useQuery({
    queryKey: key,
    queryFn: ({ signal }) => api.get<NotificationsResponse>('/notifications', { signal }),
    refetchInterval: 60_000,
  })
}

export function useMarkRead() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.post<void>(`/notifications/${id}/read`),
    onSuccess: () => client.invalidateQueries({ queryKey: key }),
  })
}

export function useMarkAllRead() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => api.post<void>('/notifications/read-all'),
    onSuccess: () => client.invalidateQueries({ queryKey: key }),
  })
}
