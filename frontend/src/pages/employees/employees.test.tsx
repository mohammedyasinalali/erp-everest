import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { EmployeeListItem, EmployeeProfile, MyLeave, PendingLeave } from '../../employees/types'
import { workingDaysBetween } from '../../calendar/api'
import { todayIso } from '../../lib/format'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const list: EmployeeListItem[] = [
  {
    id: 'sara',
    fullName: 'سارة الأحمد',
    jobTitle: 'مسؤولة قبولات',
    department: 'Admissions',
    phone: '+90',
    status: 'Active',
    awayToday: null,
    annualLeaveRemaining: 9,
    pendingRequests: 1,
    hasLogin: true,
  },
  {
    id: 'omar',
    fullName: 'عمر حداد',
    jobTitle: 'مسؤول الوكلاء',
    department: 'Agents',
    phone: '+90',
    status: 'Active',
    awayToday: { type: 'Sick', until: '2026-11-16' },
    annualLeaveRemaining: 14,
    pendingRequests: 0,
    hasLogin: false,
  },
]

const pending: PendingLeave[] = [
  {
    id: 'req1',
    employeeId: 'sara',
    employeeName: 'سارة الأحمد',
    department: 'Admissions',
    type: 'Annual',
    startsOn: '2026-11-23',
    endsOn: '2026-11-24',
    workingDays: 2,
    reason: 'مناسبة عائلية',
    requestedAt: '2026-11-15T10:00:00Z',
    annualLeaveRemaining: 9,
    step: 'Deputy',
    canReview: true,
    managerApprovedBy: 'هبة منصور',
    deputyApprovedBy: null,
  },
]

const profile: EmployeeProfile = {
  id: 'sara',
  fullName: 'سارة الأحمد',
  jobTitle: 'مسؤولة قبولات',
  department: 'Admissions',
  phone: '+90 532',
  email: null,
  hiredOn: '2024-03-01',
  annualLeaveDays: 14,
  status: 'Active',
  leftOn: null,
  notes: null,
  monthlySalary: { amount: 42000, currency: 'TRY' },
  userId: 'u-sara',
  loginEmail: 'sara@everest.local',
  awayToday: null,
  balance: { year: 2026, allowance: 14, taken: 5, pending: 2, remaining: 9 },
  canHandleLeaving: true,
  leave: [
    {
      id: 'req1',
      type: 'Annual',
      startsOn: '2026-11-23',
      endsOn: '2026-11-24',
      workingDays: 2,
      reason: 'مناسبة عائلية',
      status: 'Pending',
      requestedAt: '2026-11-15T10:00:00Z',
      reviewedAt: null,
      reviewedBy: null,
      reviewNote: null,
    },
  ],
}

type Post = { url: string; body: unknown }

function routes(posts: Post[], extra: Route[] = []): Route[] {
  return [
    ...extra,
    (url, method, init) => {
      if (method !== 'POST' && method !== 'PUT') return undefined
      if (url.includes('/auth/')) return undefined
      posts.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      if (url.endsWith('/me/leave')) return json(profile.leave[0], 201)
      if (url.endsWith('/leave')) return json({ ...profile.leave[0], status: 'Approved' }, 201)
      return new Response(null, { status: 204 })
    },
    (url) => (url.includes('/employees/summary') ? json({ activeEmployees: 7, awayToday: 2, pendingRequests: 1, leftEmployees: 1 }) : undefined),
    (url) => (url.endsWith('/leave-requests/pending') ? json(pending) : undefined),
    (url) => (url.endsWith('/employees/available-users') ? json([]) : undefined),
    (url) => (/\/api\/employees\?/.test(url) ? json(url.includes('department=Agents') ? [list[1]] : list) : undefined),
    (url) => (url.endsWith('/employees/sara') ? json(profile) : undefined),
  ]
}

const myLeave: MyLeave = {
  employeeId: 'sara',
  fullName: 'سارة الأحمد',
  jobTitle: 'مسؤولة قبولات',
  department: 'Admissions',
  balance: { year: 2026, allowance: 14, taken: 5, pending: 0, remaining: 9 },
  requests: [],
}

describe('Employees (admin)', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the numbers, who is away today, and the requests waiting for approval', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/employees')

    expect(await screen.findByText('غايبين اليوم')).toBeInTheDocument()
    const omar = (await screen.findByText('عمر حداد')).closest('tr')!
    expect(within(omar).getByText(/مرضية لحد/)).toBeInTheDocument()

    const card = screen.getByRole('heading', { name: 'طلبات إجازة بانتظار موافقتك' }).closest('section')!
    expect(within(card).getByText('مناسبة عائلية')).toBeInTheDocument()
    expect(within(card).getByText('يومين')).toBeInTheDocument()
    expect(within(card).getByText(/^23 – 24 تشرين الثاني/)).toBeInTheDocument()
    expect(within(card).getByText('باقي 9 يوم')).toBeInTheDocument()
  })

  it('approves from the list, and rejects only with a reason', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/employees')
    const card = (await screen.findByRole('heading', { name: 'طلبات إجازة بانتظار موافقتك' })).closest('section')!

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'موافقة' })))
    expect(posts).toContainEqual({ url: '/api/leave-requests/req1/approve', body: { note: null } })

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'رفض' })))
    const dialog = await screen.findByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفض' })))
    expect(posts.some((p) => p.url.endsWith('/reject'))).toBe(false)
    const reason = within(dialog).getByRole('textbox', { name: 'سبب الرفض' })
    expect(reason).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(reason, { target: { value: 'ضغط شغل' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفض' })))
    expect(posts).toContainEqual({ url: '/api/leave-requests/req1/reject', body: { note: 'ضغط شغل' } })
  })

  it('filters by department', async () => {
    const fetchMock = mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/employees')
    const table = async () => (await screen.findAllByRole('table')).at(-1)!
    expect(within(await table()).getByText('سارة الأحمد')).toBeInTheDocument()
    fireEvent.change(screen.getByLabelText('القسم'), { target: { value: 'Agents' } })
    await vi.waitFor(async () => expect(within(await table()).queryByText('سارة الأحمد')).not.toBeInTheDocument())
    expect(fetchMock.mock.calls.some(([u]) => String(u).includes('department=Agents'))).toBe(true)
  })

  it('profile shows the balance and records leave for the employee', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/employees/sara')

    expect(await screen.findByText('الباقي من إجازة 2026')).toBeInTheDocument()
    expect(screen.getByText('من أصل 14 يوم')).toBeInTheDocument()
    expect(screen.getByText('sara@everest.local')).toBeInTheDocument()
    expect(screen.getByText('الراتب ₺42,000 شهرياً')).toBeInTheDocument()
    // Leaving goes through the departure, with its decision on the account: no shortcut beside it.
    expect(screen.queryByRole('button', { name: 'ترك الشركة' })).not.toBeInTheDocument()

    const record = screen.getByRole('button', { name: 'تسجيل إجازة' })
    await act(async () => fireEvent.click(record))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText('النوع'), { target: { value: 'Sick' } })
    fireEvent.change(within(dialog).getByLabelText('من'), { target: { value: '2026-11-10' } })
    fireEvent.change(within(dialog).getByLabelText('لحد'), { target: { value: '2026-11-11' } })
    expect(within(dialog).getByText('يومين دوام')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(posts).toContainEqual({
      url: '/api/employees/sara/leave',
      body: { type: 'Sick', startsOn: '2026-11-10', endsOn: '2026-11-11', reason: null },
    })
  })

  it('is hidden from staff, who get "my leave" instead', async () => {
    mockApi({ signedIn: staff, routes: routes([], [(u) => (u.endsWith('/me/leave') ? json(myLeave) : undefined)]) })
    const { router } = await renderApp('/employees')
    expect(await screen.findByRole('link', { name: 'إجازاتي' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'الموظفين' })).not.toBeInTheDocument()
    await waitFor(() => expect(router.state.location.pathname).toBe('/'))
  })
})

describe('My leave (staff)', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('asks for leave and shows the working days while choosing dates', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: staff, routes: routes(posts, [(u, m) => (u.endsWith('/me/leave') && m === 'GET' ? json(myLeave) : undefined)]) })
    await renderApp('/my-leave')
    expect(await screen.findByText('من أصل 14 يوم')).toBeInTheDocument()

    const ask = screen.getByRole('button', { name: '+ طلب إجازة' })
    await act(async () => fireEvent.click(ask))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText('من'), { target: { value: '2999-01-02' } }) // a Wednesday
    fireEvent.change(within(dialog).getByLabelText('لحد'), { target: { value: '2999-01-08' } }) // next Tuesday
    expect(within(dialog).getByText('5 يوم دوام')).toBeInTheDocument()
    fireEvent.change(within(dialog).getByLabelText('السبب (اختياري)'), { target: { value: 'سفر' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إرسال الطلب' })))

    expect(posts).toContainEqual({
      url: '/api/me/leave',
      body: { type: 'Annual', startsOn: '2999-01-02', endsOn: '2999-01-08', reason: 'سفر' },
    })
  })

  it('asks for a start date when it is cleared', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: staff, routes: routes(posts, [(u, m) => (u.endsWith('/me/leave') && m === 'GET' ? json(myLeave) : undefined)]) })
    await renderApp('/my-leave')
    const ask = await screen.findByRole('button', { name: '+ طلب إجازة' })
    await act(async () => fireEvent.click(ask))
    const dialog = await screen.findByRole('dialog')
    const from = within(dialog).getByLabelText('من')
    fireEvent.change(from, { target: { value: '' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إرسال الطلب' })))
    expect(from).toHaveAccessibleDescription('هالحقل لازم.')
    expect(posts).toHaveLength(0)
  })

  it('explains when the dates fall on a weekend', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: staff, routes: routes(posts, [(u, m) => (u.endsWith('/me/leave') && m === 'GET' ? json(myLeave) : undefined)]) })
    await renderApp('/my-leave')
    const ask = await screen.findByRole('button', { name: '+ طلب إجازة' })
    await act(async () => fireEvent.click(ask))
    const dialog = await screen.findByRole('dialog')
    const from = within(dialog).getByLabelText('من')
    fireEvent.change(from, { target: { value: '2999-01-05' } }) // Saturday
    fireEvent.change(within(dialog).getByLabelText('لحد'), { target: { value: '2999-01-06' } }) // Sunday
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إرسال الطلب' })))
    expect(from).toHaveAccessibleDescription(/ما فيها أيام دوام/)
    expect(posts).toHaveLength(0)
  })

  it('tells staff without an employee record what to do', async () => {
    mockApi({
      signedIn: staff,
      routes: routes([], [(u) => (u.endsWith('/me/leave') ? json({ title: 'x', code: 'no_employee_record' }, 404) : undefined)]),
    })
    await renderApp('/my-leave')
    expect(await screen.findByText(/حسابك لسا مش مربوط بملف موظف/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ طلب إجازة' })).not.toBeInTheDocument()
  })
})

describe('Working days', () => {
  it('counts Monday to Friday like the server', () => {
    expect(workingDaysBetween('2026-11-16', '2026-11-22')).toBe(5)
    expect(workingDaysBetween('2026-11-21', '2026-11-22')).toBe(0)
    expect(workingDaysBetween('2026-11-19', '2026-11-23')).toBe(3)
    expect(workingDaysBetween('2026-11-20', '2026-11-19')).toBe(0)
    expect(workingDaysBetween(todayIso(), todayIso())).toBeLessThanOrEqual(1)
  })

  it('follows the company calendar', () => {
    // Friday + Saturday off, Tuesday 17 Nov a holiday: Mon 16 .. Sun 22 = Mon, Wed, Thu, Sun.
    const calendar = {
      weekendDays: ['Friday', 'Saturday'] as const,
      holidays: [{ id: 'h', name: 'x', startsOn: '2026-11-17', endsOn: '2026-11-17' }],
    }
    expect(workingDaysBetween('2026-11-16', '2026-11-22', { ...calendar, weekendDays: [...calendar.weekendDays] })).toBe(4)
  })
})

describe('Employee form', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('says under each field what is wrong, here and when the server refuses', async () => {
    const posts: Post[] = []
    const refusing: Route = (_url, method) =>
      method === 'PUT' ? json({ errors: { userId: ['This account is already linked to another employee.'] } }, 400) : undefined
    const fetchMock = mockApi({ signedIn: admin, routes: routes(posts, [refusing]) })
    await renderApp('/employees/sara')
    const edit = await screen.findByRole('button', { name: 'تعديل' })
    await act(async () => fireEvent.click(edit))
    const dialog = await screen.findByRole('dialog')
    const field = (name: string) => dialog.querySelector(`[name="${name}"]`)!
    const save = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    fireEvent.change(field('fullName'), { target: { value: ' ' } })
    fireEvent.change(field('annualLeaveDays'), { target: { value: '61' } })
    fireEvent.change(field('monthlySalary'), { target: { value: '0' } })
    await save()
    expect(field('fullName')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(field('annualLeaveDays')).toHaveAccessibleDescription('أكبر رقم مسموح 60.')
    expect(field('monthlySalary')).toHaveAccessibleDescription('أقل رقم مسموح 0.01.')
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)

    fireEvent.change(field('fullName'), { target: { value: 'سارة' } })
    fireEvent.change(field('annualLeaveDays'), { target: { value: '20' } })
    fireEvent.change(field('monthlySalary'), { target: { value: '' } })
    await save()
    expect(field('userId')).toHaveAccessibleDescription('هالحساب مربوط بموظف تاني، أو مو حساب شركة.')
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: حساب الدخول')
  })

  it('is sent with the employee form', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/employees/sara')
    const edit = await screen.findByRole('button', { name: 'تعديل' })
    await act(async () => fireEvent.click(edit))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByLabelText('الراتب الشهري (اختياري)')).toHaveValue(42000)
    fireEvent.change(within(dialog).getByLabelText('الراتب الشهري (اختياري)'), { target: { value: '1500' } })
    fireEvent.change(within(dialog).getByLabelText('العملة'), { target: { value: 'USD' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(posts[0]).toMatchObject({ url: '/api/employees/sara', body: { monthlySalary: { amount: 1500, currency: 'USD' } } })
  })
})
