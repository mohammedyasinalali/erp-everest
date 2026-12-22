import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { TaskRow } from '../../tasks/types'
import { json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const base: TaskRow = {
  id: 't1',
  title: 'اتصل بأحمد بخصوص الديكونت',
  description: null,
  department: 'Agents',
  priority: 'High',
  status: 'Open',
  dueOn: '2026-11-10',
  overdue: true,
  requiresApproval: false,
  assignee: { id: '2', name: 'سارة' },
  createdBy: { id: '1', name: 'محمد' },
  student: null,
  agent: { id: 'a1', name: 'أحمد العلي' },
  returnNote: null,
  createdAt: '2026-11-01T10:00:00Z',
  completedAt: null,
  canEdit: false,
  canComplete: true,
  canApprove: false,
}

const awaiting: TaskRow = {
  ...base,
  id: 't2',
  title: 'تقرير العمولات',
  priority: 'Normal',
  status: 'AwaitingApproval',
  overdue: false,
  dueOn: null,
  agent: null,
  requiresApproval: true,
  canEdit: true,
  canComplete: false,
  canApprove: true,
}

type Call = { url: string; method: string; body: unknown }

function routes(calls: Call[], lists: string[] = []): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return json(base, method === 'POST' && url === '/api/tasks' ? 201 : 200)
    },
    (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: '2', name: 'سارة' }]) : undefined),
    (url) => {
      if (!url.startsWith('/api/tasks?')) return undefined
      lists.push(url)
      return json(url.includes('view=Created') ? [awaiting] : [base])
    },
    (url) => (url.includes('/api/agents?') ? json([{ id: 'a1', fullName: 'أحمد العلي', status: 'Active' }]) : undefined),
    (url) => (url.includes('/api/students?') ? json([]) : undefined),
  ]
}

describe('Tasks page', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists my tasks with what matters and finishes one', async () => {
    const calls: Call[] = []
    const lists: string[] = []
    mockApi({ signedIn: staff, routes: routes(calls, lists) })
    await renderApp('/tasks')

    const row = (await screen.findByText('اتصل بأحمد بخصوص الديكونت')).closest('li')!
    expect(lists[0]).toBe('/api/tasks?view=Mine&filter=Open')
    expect(within(row).getByText(/متأخرة/)).toBeInTheDocument()
    expect(within(row).getByText('مستعجلة')).toBeInTheDocument()
    expect(within(row).getByRole('link', { name: 'أحمد العلي' })).toHaveAttribute('href', '/agents/a1')
    const done = within(row).getByRole('button', { name: 'خلّصت: اتصل بأحمد بخصوص الديكونت' })
    await act(async () => fireEvent.click(done))
    expect(calls[0]).toMatchObject({ url: '/api/tasks/t1/complete', method: 'POST' })
  })

  it('opens on the view and filter from the address, then approves or returns', async () => {
    const calls: Call[] = []
    const lists: string[] = []
    mockApi({ signedIn: staff, routes: routes(calls, lists) })
    await renderApp('/tasks?view=Created&filter=Awaiting')

    const row = (await screen.findByText('تقرير العمولات')).closest('li')!
    expect(lists[0]).toBe('/api/tasks?view=Created&filter=Awaiting')
    expect(screen.getByRole('tab', { name: 'يلي عطيتها' })).toHaveAttribute('aria-selected', 'true')
    expect(within(row).getByText('بانتظار موافقتك')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'موافقة' })))
    expect(calls[0]).toMatchObject({ url: '/api/tasks/t2/approve', method: 'POST' })

    const back = within(row).getByRole('button', { name: 'رجّعها' })
    await waitFor(() => expect(back).toBeEnabled())
    await act(async () => fireEvent.click(back))
    const dialog = screen.getByRole('dialog', { name: 'رجّع المهمة' })
    fireEvent.change(within(dialog).getByLabelText('شو ناقص؟'), { target: { value: 'ناقص صورة' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رجّعها' })))
    expect(calls[1]).toEqual({ url: '/api/tasks/t2/return', method: 'POST', body: { note: 'ناقص صورة' } })
  })

  it('keeps the delete dialog open and shows the error when deleting fails', async () => {
    const failing: Route = (_url, method) => (method === 'DELETE' ? json({ title: 'x' }, 500) : undefined)
    mockApi({ signedIn: staff, routes: [failing, ...routes([])] })
    await renderApp('/tasks?view=Created&filter=Awaiting')
    const row = (await screen.findByText('تقرير العمولات')).closest('li')!
    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'حذف تقرير العمولات' })))
    const dialog = screen.getByRole('dialog', { name: 'حذف «تقرير العمولات»؟' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حذف' })))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('ما زبط الحفظ')
    expect(screen.getByRole('dialog', { name: 'حذف «تقرير العمولات»؟' })).toBe(dialog)
  })

  it('switching tabs asks for that view', async () => {
    const lists: string[] = []
    mockApi({ signedIn: staff, routes: routes([], lists) })
    await renderApp('/tasks')
    await screen.findByText('اتصل بأحمد بخصوص الديكونت')
    await act(async () => fireEvent.click(screen.getByRole('tab', { name: 'الكل' })))
    fireEvent.click(screen.getByRole('button', { name: 'متأخرة' }))
    await waitFor(() => expect(lists.at(-1)).toBe('/api/tasks?view=All&filter=Overdue'))
  })

  it('says under each field of a task what is missing', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: staff, routes: routes(calls) })
    await renderApp('/tasks')
    await screen.findByText('اتصل بأحمد بخصوص الديكونت')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ أضف مهمة' })))
    const dialog = screen.getByRole('dialog', { name: 'مهمة جديدة' })
    fireEvent.change(within(dialog).getByLabelText('مربوطة بـ'), { target: { value: 'student' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    expect(within(dialog).getByRole('textbox', { name: 'المهمة' })).toHaveAccessibleDescription('هالحقل لازم.')
    expect(within(dialog).getByRole('combobox', { name: 'الطالب' })).toHaveAccessibleDescription('اختار من الخيارات.')
    // Not about a student after all: nothing to choose any more.
    fireEvent.change(within(dialog).getByLabelText('مربوطة بـ'), { target: { value: 'none' } })
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: المهمة.')
    expect(calls).toHaveLength(0)
  })

  it('adds a task for a colleague about an agent', async () => {
    const calls: Call[] = []
    const manager = { ...staff, position: 'AdmissionsManager' as const, permissions: ['tasks.assign' as const] }
    mockApi({ signedIn: manager, routes: routes(calls) })
    await renderApp('/tasks')
    await screen.findByText('اتصل بأحمد بخصوص الديكونت')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ أضف مهمة' })))
    const dialog = screen.getByRole('dialog', { name: 'مهمة جديدة' })
    fireEvent.change(within(dialog).getByLabelText('المهمة'), { target: { value: ' جهّز العقد ' } })
    await within(dialog).findByRole('option', { name: 'سارة' })
    fireEvent.change(within(dialog).getByLabelText('لمين؟'), { target: { value: '2' } })
    fireEvent.change(within(dialog).getByLabelText('القسم'), { target: { value: 'Documents' } })
    fireEvent.change(within(dialog).getByLabelText('الموعد'), { target: { value: '2026-12-10' } })
    fireEvent.click(within(dialog).getByLabelText('مستعجلة'))
    fireEvent.click(within(dialog).getByLabelText('بدها موافقتي لما تخلص'))
    fireEvent.change(within(dialog).getByLabelText('مربوطة بـ'), { target: { value: 'agent' } })
    await within(dialog).findByRole('option', { name: 'أحمد العلي' })
    fireEvent.change(within(dialog).getByLabelText('الوكيل'), { target: { value: 'a1' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    expect(calls[0]).toEqual({
      url: '/api/tasks',
      method: 'POST',
      body: {
        title: 'جهّز العقد', description: null, department: 'Documents', assigneeId: '2', dueOn: '2026-12-10',
        priority: 'High', requiresApproval: true, studentId: null, agentId: 'a1',
      },
    })
  })

  it('lets an employee write a task only for themselves', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: staff, routes: routes(calls) })
    await renderApp('/tasks')
    await screen.findByText('اتصل بأحمد بخصوص الديكونت')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ أضف مهمة' })))
    const dialog = screen.getByRole('dialog', { name: 'مهمة جديدة' })
    expect(within(dialog).getByLabelText('لمين؟')).toHaveValue('إلي')
    expect(within(dialog).getByText('المدير بس بيعطي مهام لغيره. هي تذكير إلك.')).toBeInTheDocument()
    expect(within(dialog).queryByLabelText('بدها موافقتي لما تخلص')).not.toBeInTheDocument()
    fireEvent.change(within(dialog).getByLabelText('المهمة'), { target: { value: 'رد على الطالب' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    expect(calls[0]).toMatchObject({ url: '/api/tasks', method: 'POST', body: { assigneeId: '2', requiresApproval: false } })
  })
})

describe('Tasks on the home page and menu', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the task distribution card and the menu count', async () => {
    mockApi({
      signedIn: staff,
      routes: [
        (url) =>
          url.endsWith('/api/tasks/summary')
            ? json({
                open: 24, overdue: 5, awaitingMyApproval: 3, mineOpen: 4,
                departments: [{ department: 'Agents', done: 8, total: 12 }, { department: 'HumanResources', done: 5, total: 6 }],
              })
            : undefined,
        (url) => (url.endsWith('/api/nav/counts') ? json({ receiptsToReview: 0, studentsMissingReceipts: 0, leaveRequests: null, myTasks: 4 }) : undefined),
      ],
    })
    await renderApp('/')
    const card = (await screen.findByRole('heading', { name: 'توزيع المهام' })).closest('section')!
    expect(await within(card).findByText('24 مهمة مفتوحة')).toBeInTheDocument()
    expect(within(card).getByText('5 متأخرة')).toBeInTheDocument()
    expect(within(card).getByText('3 بانتظار موافقتك')).toBeInTheDocument()
    expect(within(card).getByText('8 من 12 خلصت')).toBeInTheDocument()
    expect(within(card).getByRole('link', { name: '+ أضف مهمة' })).toHaveAttribute('href', '/tasks?new=1')
    expect(screen.getByLabelText('4 مهام إلك مفتوحة')).toBeInTheDocument()
  })
})
