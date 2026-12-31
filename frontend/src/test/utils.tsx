import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { vi } from 'vitest'
import { AuthProvider } from '../auth/AuthProvider'
import type { CurrentUser } from '../auth/types'
import i18n from '../i18n'
import { routes } from '../router'

export const admin: CurrentUser = {
  id: '1',
  fullName: 'محمد',
  email: 'admin@everest.local',
  role: 'Admin',
  agentId: null,
  preferredLanguage: 'ar',
  mustChangePassword: false,
  position: 'Ceo',
  permissions: [
    'users.manage',
    'users.manage_managers',
    'agents.create',
    'agents.manage',
    'enrollments.manage',
    'applications.edit_registered',
    'agents.transfer',
    'agents.approve_transfer',
    'data.export',
    'audit.view',
    'data.import',
    'agreements.manage',
    'applications.route',
    'commissions.manage',
    'commissions.review', 'payouts.approve', 'leads.manage', 'leads.all', 'offers.approve', 'reports.view', 'reports.manage',
    'treasury.view', 'treasury.record', 'treasury.supervise', 'treasury.govern', 'founder.account',
    'payroll.manage', 'payroll.approve',
    'grants.view', 'grants.manage', 'grants.sell', 'grants.approve-loss', 'grants.value',
    'services.manage', 'funding.manage', 'students.edit', 'programs.manage', 'departures.open',
  ],
  twoFactorEnabled: true,
}

export const staff: CurrentUser = {
  ...admin,
  id: '2',
  fullName: 'سارة',
  role: 'Staff',
  position: 'AdmissionsOfficer',
  permissions: [],
  twoFactorEnabled: false,
}

export const agent: CurrentUser = {
  ...admin,
  id: '3',
  fullName: 'أحمد العلي',
  role: 'Agent',
  agentId: 'a1',
  position: null,
  permissions: [],
  twoFactorEnabled: false,
}

export const portalSummary = {
  fullName: 'أحمد العلي',
  city: 'إسطنبول',
  missingReceipts: 2,
  pendingReview: 1,
  dueCommissionCount: 3,
  commissionsDue: [{ amount: 1150, currency: 'USD' }],
  studentCount: 14,
  newStudentsThisMonth: 2,
  missingDocuments: 1,
}

export const emptyDashboard = {
  agents: { active: 0, missingReceipts: 0, agentsWithMissingReceipts: 0 },
  employees: null,
  documents: { total: 0, endingSoon: 0 },
  decisions: { receiptsToReview: 0, leaveRequests: 0, dueCommissions: 0, commissionsDue: [] },
  reminders: [],
}

export type Route = (url: string, method: string, init?: RequestInit) => Response | undefined

export function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

/**
 * Fakes the backend. `signedIn` is who /auth/me returns (null = no session);
 * `loginResult` is what POST /auth/login answers.
 */
export function mockApi(options: {
  signedIn: CurrentUser | null
  loginResult?: CurrentUser | { status: number; code?: string }
  /** Extra API routes, tried before the built-in auth ones. */
  routes?: Route[]
}) {
  let current = options.signedIn
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const method = init?.method ?? 'GET'
    for (const route of options.routes ?? []) {
      const response = route(url, method, init)
      if (response) return response
    }
    if (url.endsWith('/auth/me')) return current ? json(current) : json({ title: 'Unauthorized' }, 401)
    if (url.endsWith('/auth/change-password')) {
      if (current) current = { ...current, mustChangePassword: false }
      return new Response(null, { status: 204 })
    }
    if (url.endsWith('/auth/logout')) {
      current = null
      return new Response(null, { status: 204 })
    }
    if (url.endsWith('/auth/login') && method === 'POST') {
      const result = options.loginResult
      if (result && 'role' in result) {
        current = result
        return json(result)
      }
      return json({ title: 'Error', code: result?.code }, result?.status ?? 401)
    }
    if (url.includes('/health')) return new Response('Healthy', { status: 200 })
    if (url.endsWith('/portal/summary')) return json(portalSummary)
    if (url.endsWith('/api/notifications')) return json({ unread: 0, items: [] })
    if (url.endsWith('/api/dashboard')) return json(emptyDashboard)
    if (url.endsWith('/api/calendar')) return json({ weekendDays: ['Saturday', 'Sunday'], holidays: [], canEdit: false })
    if (url.endsWith('/api/universities')) return json([])
    if (url.endsWith('/api/nav/counts')) return json({ receiptsToReview: 0, studentsMissingReceipts: 0, leaveRequests: null, myTasks: 0 })
    if (url.endsWith('/api/tasks/summary')) return json({ open: 0, overdue: 0, awaitingMyApproval: 0, mineOpen: 0, departments: [] })
    return json({}, 404)
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

export async function renderApp(path: string) {
  await act(() => i18n.changeLanguage('ar'))
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const view = render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <RouterProvider router={router} />
      </AuthProvider>
    </QueryClientProvider>,
  )
  return { ...view, router, queryClient }
}
