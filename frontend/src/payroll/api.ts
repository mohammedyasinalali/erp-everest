import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../lib/api'
import type {
  AdjustmentRow,
  ApprovalsView,
  ContractRow,
  ItemRow,
  PayrollEmployee,
  MonthView,
  PayslipSummary,
  PayslipView,
  SaveContract,
  SaveItem,
} from './types'

export function usePayrollMonth(month: string) {
  return useQuery({
    queryKey: ['payroll', 'month', month],
    queryFn: ({ signal }) => api.get<MonthView>(`/payroll/months/${month}`, { signal }),
  })
}

export function usePayrollEmployee(employeeId: string) {
  return useQuery({
    queryKey: ['payroll', 'employee', employeeId],
    queryFn: ({ signal }) => api.get<PayrollEmployee>(`/payroll/employees/${employeeId}`, { signal }),
  })
}

export function useContracts(employeeId: string) {
  return useQuery({
    queryKey: ['payroll', 'contracts', employeeId],
    queryFn: ({ signal }) => api.get<ContractRow[]>(`/payroll/employees/${employeeId}/contracts`, { signal }),
  })
}

export function usePayslip(id: string) {
  return useQuery({
    queryKey: ['payroll', 'payslip', id],
    queryFn: ({ signal }) => api.get<PayslipView>(`/payroll/payslips/${id}`, { signal }),
  })
}

export function usePayrollApprovals() {
  return useQuery({
    queryKey: ['payroll', 'approvals'],
    queryFn: ({ signal }) => api.get<ApprovalsView>('/payroll/approvals', { signal }),
  })
}

export function useMyPayslips() {
  return useQuery({
    queryKey: ['payroll', 'mine'],
    queryFn: ({ signal }) => api.get<PayslipSummary[]>('/payroll/mine', { signal }),
  })
}

/** Pay moves what the treasury owes and the dashboard's approvals, so every change refreshes all three. */
function usePayrollMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['payroll'] })
      void client.invalidateQueries({ queryKey: ['treasury'] })
      void client.invalidateQueries({ queryKey: ['reports'] })
      void client.invalidateQueries({ queryKey: ['employees'] })
    },
  })
}

export function useAddContract() {
  return usePayrollMutation(({ employeeId, body }: { employeeId: string; body: SaveContract }) =>
    api.post<ContractRow>(`/payroll/employees/${employeeId}/contracts`, body),
  )
}

export function useAddItem() {
  return usePayrollMutation((body: SaveItem) => api.post<ItemRow>('/payroll/items', body))
}

export type Decision = { approve: boolean; note?: string }

export function useDecide() {
  return usePayrollMutation(
    ({ what, id, decision }: { what: 'contracts' | 'items' | 'adjustments'; id: string; decision: Decision }) =>
      api.post<unknown>(`/payroll/${what}/${id}/decide`, decision),
  )
}

export function useDispute() {
  return usePayrollMutation(({ id, note }: { id: string; note: string }) => api.post<ItemRow>(`/payroll/items/${id}/dispute`, { note }))
}

export function useSettleDispute() {
  return usePayrollMutation((id: string) => api.post<ItemRow>(`/payroll/items/${id}/settle`, {}))
}

export function useCloseMonth() {
  return usePayrollMutation((month: string) => api.post<MonthView>(`/payroll/months/${month}/close`, {}))
}

export function useAdjust() {
  return usePayrollMutation(({ payslipId, amount, reason }: { payslipId: string; amount: number; reason: string }) =>
    api.post<AdjustmentRow>(`/payroll/payslips/${payslipId}/adjustments`, { amount, reason }),
  )
}
