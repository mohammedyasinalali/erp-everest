import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, agent, json, mockApi, renderApp, staff, type Route } from '../test/utils'

const dashboard = {
  agents: { active: 42, missingReceipts: 7, agentsWithMissingReceipts: 5 },
  employees: { active: 36, awayToday: 4 },
  documents: { total: 318, endingSoon: 3 },
  decisions: { receiptsToReview: 4, leaveRequests: 1, dueCommissions: 9, commissionsDue: [{ amount: 6250, currency: 'USD' }] },
  reminders: [
    {
      kind: 'LeaveRequest',
      data: { employee: 'سارة الأحمد', days: '2', from: '2026-11-23', to: '2026-11-24' },
      at: new Date(Date.now() - 86_400_000).toISOString(),
      link: '/employees/sara',
      actionId: 'leave1',
    },
    { kind: 'OverdueReceipts', data: { agent: 'أحمد العلي', count: '2', oldestDays: '46' }, at: null, link: '/agents/ahmad', actionId: null },
    {
      kind: 'ContractEnding',
      data: { agent: 'مراد يلماز', date: '2026-12-02', daysLeft: '14' },
      at: null,
      link: '/agents/murat',
      actionId: null,
    },
    {
      kind: 'DocumentEnding',
      data: { title: 'عقد إيجار', party: 'شركة العقارات', date: '2026-12-06', daysLeft: '14' },
      at: null,
      link: '/documents/rent',
      actionId: null,
    },
    {
      kind: 'DocumentEnding',
      data: { title: 'ملف الشركة', party: '', date: '2026-12-07', daysLeft: '15' },
      at: null,
      link: '/documents/info',
      actionId: null,
    },
  ],
}

type Post = { url: string; body: unknown }

function routes(posts: Post[], extra: Route[] = []): Route[] {
  return [
    ...extra,
    (url, method, init) => {
      if (method !== 'POST' || url.includes('/auth/')) return undefined
      posts.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return new Response(null, { status: 204 })
    },
    (url) => (url.endsWith('/api/dashboard') ? json(dashboard) : undefined),
  ]
}

const bell = {
  unread: 2,
  items: [
    {
      id: 'n1',
      type: 'ReceiptUploaded',
      data: { agent: 'أحمد العلي', student: 'عمر الشامي', amount: '2100', currency: 'USD' },
      link: '/agents/ahmad',
      createdAt: new Date(Date.now() - 3_600_000).toISOString(),
      isRead: false,
    },
    {
      id: 'n2',
      type: 'LeaveRequested',
      data: { employee: 'سارة الأحمد', type: 'Annual', days: '2', from: '2026-11-23', to: '2026-11-24' },
      link: '/employees/sara',
      createdAt: new Date(Date.now() - 7_200_000).toISOString(),
      isRead: false,
    },
    {
      id: 'n3',
      type: 'CommissionsPaid',
      data: { count: '3', total: '850 USD; 300 EUR' },
      link: '/portal/commissions',
      createdAt: new Date(Date.now() - 86_400_000 * 3).toISOString(),
      isRead: true,
    },
  ],
}

describe('Dashboard', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('reminds about documents that end soon', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/')

    const rent = (await screen.findByText('عقد إيجار · شركة العقارات بينتهي بتاريخ 6 كانون الأول 2026')).closest('li')!
    expect(within(rent).getByRole('link', { name: 'فتح' })).toHaveAttribute('href', '/documents/rent')
    expect(screen.getByText('ملف الشركة بينتهي بتاريخ 7 كانون الأول 2026')).toBeInTheDocument()
  })

  it('shows the banner, department numbers and decisions like the mockup', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/')

    expect(await screen.findByRole('status')).toHaveTextContent(
      'اليوم عندك 7 ديكونتات ناقصة و4 ديكونتات للمراجعة وطلب إجازة بتحتاج متابعة.',
    )
    const departments = screen.getByRole('heading', { name: 'الأقسام' }).closest('section')!
    expect(within(departments).getByText('42')).toBeInTheDocument()
    expect(within(departments).getByText('7 أقساط متأخرة')).toBeInTheDocument()
    expect(within(departments).getByText('4 غايبين اليوم')).toBeInTheDocument()
    expect(within(departments).getByText('3 مستندات قربت تنتهي')).toBeInTheDocument()
    expect(within(departments).getByRole('link', { name: /المستندات/ })).toHaveAttribute('href', '/documents')
    expect(within(departments).getByRole('link', { name: /الموظفين/ })).toHaveAttribute('href', '/employees')

    const decisions = screen.getByRole('heading', { name: 'بتحتاج قرارك' }).closest('section')!
    expect(within(decisions).getByText('$6,250')).toBeInTheDocument()
    expect(within(decisions).getByText('ديكونتات للمراجعة')).toBeInTheDocument()
  })

  it('lists reminders with the right action, and approves leave in place', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/')
    const card = (await screen.findByRole('heading', { name: 'إشعارات وتذكيرات' })).closest('section')!

    const items = within(card).getAllByRole('listitem')
    expect(items[0]).toHaveTextContent('طلب إجازة من سارة الأحمد: يومين')
    expect(items[0]).toHaveTextContent('أمس')
    expect(items[1]).toHaveTextContent('أحمد العلي (وكيل): قسطين متأخرين')
    expect(within(items[1]).getByRole('link', { name: 'عرض' })).toHaveAttribute('href', '/agents/ahmad')
    expect(items[2]).toHaveTextContent('عقد مراد يلماز بينتهي بعد 14 يوم')
    expect(within(items[2]).getByRole('link', { name: 'فتح' })).toBeInTheDocument()

    await act(async () => fireEvent.click(within(items[0]).getByRole('button', { name: 'موافقة' })))
    expect(posts).toContainEqual({ url: '/api/leave-requests/leave1/approve', body: { note: null } })
  })

  it('approving leave refreshes the employee screens and the menu badge', async () => {
    const fetchMock = mockApi({ signedIn: admin, routes: routes([]) })
    const { queryClient } = await renderApp('/')
    const card = (await screen.findByRole('heading', { name: 'إشعارات وتذكيرات' })).closest('section')!
    const navCalls = () => fetchMock.mock.calls.filter(([u]) => String(u).endsWith('/api/nav/counts')).length
    await waitFor(() => expect(navCalls()).toBeGreaterThan(0))
    queryClient.setQueryData(['employees', 'pending'], [])
    const before = navCalls()

    await act(async () => fireEvent.click(within(within(card).getAllByRole('listitem')[0]).getByRole('button', { name: 'موافقة' })))
    await waitFor(() => expect(navCalls()).toBeGreaterThan(before))
    expect(queryClient.getQueryState(['employees', 'pending'])?.isInvalidated).toBe(true)
  })

  it('hides HR numbers from staff', async () => {
    mockApi({ signedIn: staff, routes: routes([], [(u) => (u.endsWith('/api/dashboard') ? json({ ...dashboard, employees: null, reminders: [] }) : undefined)]) })
    await renderApp('/')
    const departments = (await screen.findByRole('heading', { name: 'الأقسام' })).closest('section')!
    expect(within(departments).queryByText('الموظفين')).not.toBeInTheDocument()
    expect(screen.getByText('ما في شي بيحتاجك هلأ 👌')).toBeInTheDocument()
    // Receipts wait for whoever records payments: no line about them for anyone else.
    expect(screen.queryByText('ديكونتات للمراجعة')).not.toBeInTheDocument()
  })
})

describe('Notification bell', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the unread count and the latest notifications in the reader\'s language', async () => {
    mockApi({ signedIn: admin, routes: routes([], [(u) => (u.endsWith('/api/notifications') ? json(bell) : undefined)]) })
    await renderApp('/')

    const button = await screen.findByRole('button', { name: 'الإشعارات: 2 جداد' })
    await act(async () => fireEvent.click(button))
    const panel = screen.getByRole('dialog', { name: 'الإشعارات' })
    expect(panel).toHaveTextContent('ديكونت جديد من أحمد العلي لـ عمر الشامي ($2,100)')
    expect(panel).toHaveTextContent('طلب إجازة سنوية من سارة الأحمد: يومين')
    expect(panel).toHaveTextContent('انصرفتلك 3 عمولات: $850 · €300')
    expect(panel).toHaveTextContent('قبل ساعة')
  })

  it('opening a notification marks it read and goes to its page', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts, [(u, m) => (u.endsWith('/api/notifications') && m === 'GET' ? json(bell) : undefined)]) })
    const { router } = await renderApp('/')
    const bellButton = await screen.findByRole('button', { name: 'الإشعارات: 2 جداد' })
    await act(async () => fireEvent.click(bellButton))

    await act(async () => fireEvent.click(screen.getByText(/ديكونت جديد من أحمد العلي/)))
    expect(posts.map((p) => p.url)).toContain('/api/notifications/n1/read')
    await vi.waitFor(() => expect(router.state.location.pathname).toBe('/agents/ahmad'))
  })

  it('marks everything read', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts, [(u, m) => (u.endsWith('/api/notifications') && m === 'GET' ? json(bell) : undefined)]) })
    await renderApp('/')
    const bellButton = await screen.findByRole('button', { name: 'الإشعارات: 2 جداد' })
    await act(async () => fireEvent.click(bellButton))
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تعليم الكل كمقروء' })))
    expect(posts.map((p) => p.url)).toContain('/api/notifications/read-all')
  })

  it('is in the agent portal too', async () => {
    mockApi({ signedIn: agent, routes: routes([], [(u) => (u.endsWith('/api/notifications') ? json({ unread: 0, items: [] }) : undefined)]) })
    await renderApp('/portal')
    const button = await screen.findByRole('button', { name: 'الإشعارات' })
    await act(async () => fireEvent.click(button))
    expect(screen.getByText('ما في إشعارات لسا.')).toBeInTheDocument()
  })
})
