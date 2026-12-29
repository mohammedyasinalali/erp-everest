import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import type { EmployeeProfile, MyLeave, PendingLeave } from '../../employees/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const salesManager: CurrentUser = { ...staff, id: 'm1', fullName: 'هبة', position: 'SalesManager' }

function request(overrides: Partial<PendingLeave> = {}): PendingLeave {
  return {
    id: 'req1',
    employeeId: 'sara',
    employeeName: 'سارة الأحمد',
    department: 'Sales',
    type: 'Annual',
    startsOn: '2026-12-21',
    endsOn: '2026-12-22',
    workingDays: 2,
    reason: 'مناسبة عائلية',
    requestedAt: '2026-12-10T10:00:00Z',
    annualLeaveRemaining: 9,
    step: 'Manager',
    canReview: true,
    managerApprovedBy: null,
    deputyApprovedBy: null,
    ...overrides,
  }
}

const myLeave: MyLeave = {
  employeeId: 'me',
  fullName: 'هبة',
  jobTitle: 'مديرة مبيعات',
  department: 'Sales',
  balance: { year: 2026, allowance: 14, taken: 0, pending: 2, remaining: 14 },
  requests: [
    {
      id: 'own',
      type: 'Annual',
      startsOn: '2026-12-28',
      endsOn: '2026-12-29',
      workingDays: 2,
      reason: null,
      status: 'Pending',
      requestedAt: '2026-12-10T10:00:00Z',
      reviewedAt: null,
      reviewedBy: null,
      reviewNote: null,
      step: 'Ceo',
      managerApprovedBy: null,
      deputyApprovedBy: 'محمود',
    },
  ],
}

const profile: EmployeeProfile = {
  id: 'sara',
  fullName: 'سارة الأحمد',
  jobTitle: 'مستشارة مبيعات',
  department: 'Sales',
  phone: '+90 532',
  email: null,
  hiredOn: '2024-03-01',
  annualLeaveDays: 14,
  status: 'Active',
  leftOn: null,
  notes: null,
  monthlySalary: null,
  userId: 'u-sara',
  loginEmail: 'sara@everest.local',
  manager: { id: 'm1', name: 'هبة' },
  awayToday: null,
  balance: { year: 2026, allowance: 14, taken: 0, pending: 0, remaining: 14 },
  leave: [],
  canHandleLeaving: true,
}

type Post = { url: string; body: unknown }

function routes(posts: Post[], pending: PendingLeave[]): Route[] {
  return [
    (url, method, init) => {
      if ((method !== 'POST' && method !== 'PUT') || url.includes('/auth/')) return undefined
      posts.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return url.endsWith('/employees/sara') ? json(profile) : new Response(null, { status: 204 })
    },
    (url) => (url.endsWith('/leave-requests/pending') ? json(pending) : undefined),
    (url) => (url.endsWith('/me/leave') ? json(myLeave) : undefined),
    (url) => (url.includes('/employees/summary') ? json({ activeEmployees: 1, awayToday: 0, pendingRequests: 1, leftEmployees: 0 }) : undefined),
    (url) => (/\/api\/employees\?/.test(url) ? json([]) : undefined),
    (url) => (url.endsWith('/employees/available-users') ? json([]) : undefined),
    (url) =>
      url.endsWith('/employees/managers')
        ? json([
            { id: 'm1', fullName: 'هبة', position: 'SalesManager' },
            { id: 'm2', fullName: 'رامي', position: 'AdmissionsManager' },
          ])
        : undefined,
    (url) => (url.endsWith('/employees/sara') ? json(profile) : undefined),
  ]
}

describe('Leave approval chain', () => {
  afterEach(() => vi.unstubAllGlobals())

  it("lets a manager approve their team's request from \"my leave\", without opening employee files", async () => {
    const posts: Post[] = []
    mockApi({ signedIn: salesManager, routes: routes(posts, [request()]) })
    await renderApp('/my-leave')

    const card = (await screen.findByRole('heading', { name: 'طلبات إجازة فريقك' }, slow)).closest('section')!
    expect(within(card).getByText('سارة الأحمد')).toBeInTheDocument()
    expect(within(card).queryByRole('link', { name: 'سارة الأحمد' })).not.toBeInTheDocument()
    expect(within(card).getByText('بانتظار المدير')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'موافقة' })))
    expect(posts).toEqual([{ url: '/api/leave-requests/req1/approve', body: { note: null } }])
  })

  it('shows staff their own request with the step it waits for and who already approved', async () => {
    mockApi({ signedIn: staff, routes: routes([], []) })
    await renderApp('/my-leave')

    expect(await screen.findByText('بانتظار المدير التنفيذي', {}, slow)).toBeInTheDocument()
    expect(screen.getByText('النائب: محمود')).toBeInTheDocument()
    // Nobody on their team waits for them, so there's no team list.
    expect(screen.queryByRole('heading', { name: 'طلبات إجازة فريقك' })).not.toBeInTheDocument()
  })

  it('shows management every request with whose step it is at, and buttons only on their own steps', async () => {
    mockApi({
      signedIn: admin,
      routes: routes([], [
        request({ id: 'a', step: 'Manager', canReview: false, employeeName: 'سارة الأحمد' }),
        request({ id: 'b', step: 'Ceo', canReview: true, employeeName: 'عمر حداد', managerApprovedBy: 'هبة', deputyApprovedBy: 'محمود' }),
      ]),
    })
    await renderApp('/employees')

    const atManager = (await screen.findByText('سارة الأحمد', {}, slow)).closest('tr')!
    expect(within(atManager).getByText('بانتظار المدير')).toBeInTheDocument()
    expect(within(atManager).queryByRole('button', { name: 'موافقة' })).not.toBeInTheDocument()

    const atCeo = screen.getByText('عمر حداد').closest('tr')!
    expect(within(atCeo).getByText('بانتظار المدير التنفيذي')).toBeInTheDocument()
    expect(within(atCeo).getByText('المدير: هبة · النائب: محمود')).toBeInTheDocument()
    expect(within(atCeo).getByRole('button', { name: 'موافقة' })).toBeInTheDocument()
  })

  it('sends the direct manager with the employee form', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts, []) })
    await renderApp('/employees/sara')

    expect(await screen.findByText('المدير: هبة', {}, slow)).toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تعديل' })))
    const dialog = await screen.findByRole('dialog')
    const select = within(dialog).getByLabelText(/^المدير المباشر/)
    await within(dialog).findByRole('option', { name: 'رامي' })
    expect(select).toHaveValue('m1')
    fireEvent.change(select, { target: { value: 'm2' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    expect(posts[0]).toMatchObject({ url: '/api/employees/sara', body: { managerId: 'm2' } })
  })
})
