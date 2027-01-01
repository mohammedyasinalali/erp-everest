import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AssetRow, DepartureView } from '../../employees/departure'
import type { EmployeeProfile } from '../../employees/types'
import { admin, json, mockApi, renderApp, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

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
  monthlySalary: null,
  userId: 'u-sara',
  loginEmail: 'sara@everest.local',
  awayToday: null,
  balance: { year: 2026, allowance: 14, taken: 0, pending: 0, remaining: 14 },
  leave: [],
  canHandleLeaving: true,
} as unknown as EmployeeProfile

const laptop: AssetRow = {
  id: 'a1',
  kind: 'Device',
  name: 'لابتوب Dell',
  identifier: 'SN-7781',
  givenOn: '2025-01-10',
  returnedOn: null,
  returnNote: null,
  returnedTo: null,
  note: null,
}

const departure: DepartureView = {
  id: 'dep1',
  employee: { id: 'sara', name: 'سارة الأحمد' },
  userId: 'u-sara',
  position: 'AdmissionsOfficer',
  accountActive: true,
  lastDay: '2026-12-31',
  reason: 'استقالة',
  openedBy: { id: '1', name: 'محمد' },
  openedAt: '2026-12-01T09:00:00Z',
  status: 'Open',
  decision: 'Pending',
  decidedBy: null,
  decidedAt: null,
  decisionNote: null,
  handoverUntil: null,
  handoverPermissions: [],
  handoverOver: false,
  closedBy: null,
  closedAt: null,
  settlementNote: null,
  checklist: { assetsHeld: [laptop], openTasks: [{ id: 't1', name: 'متابعة ملف طالب' }], cashLocations: [], extraPermissions: 0, students: 3, owesCompany: 0, owedByThem: [], owedToThem: [], settled: false },
  positionPermissions: ['applications.route', 'data.export'],
}

type Call = { url: string; body: unknown }

function routes(calls: Call[], current: DepartureView | null, assets: AssetRow[] = [laptop]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return json(url.includes('asset') ? laptop : departure, 200)
    },
    (url) => (url.endsWith('/employees/sara/assets') ? json(assets) : undefined),
    (url) => (url.endsWith('/employees/sara/departure') ? (current ? json(current) : new Response(null, { status: 204 })) : undefined),
    (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: 'u-omar', name: 'عمر حداد' }, { id: 'u-sara', name: 'سارة الأحمد' }]) : undefined),
    (url) => (url.endsWith('/employees/managers') || url.endsWith('/employees/available-users') ? json([]) : undefined),
    (url) => (url.endsWith('/employees/sara') ? json(profile) : undefined),
  ]
}

describe('Employee departure (R09-04)', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('records what the employee holds, takes it back, and starts the departure', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, null) })
    await renderApp('/employees/sara')

    const held = (await screen.findByRole('heading', { name: 'العهدة: أجهزة وحسابات ومفاتيح' }, slow)).closest('section')!
    expect(await within(held).findByText('لابتوب Dell')).toBeInTheDocument()
    expect(within(held).getByText('SN-7781')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(held).getByRole('button', { name: '+ إضافة عهدة' })))
    let dialog = screen.getByRole('dialog', { name: 'إضافة عهدة' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const name = within(dialog).getByRole('textbox', { name: 'الاسم' })
    expect(name).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(within(dialog).getByLabelText('النوع'), { target: { value: 'Key' } })
    fireEvent.change(name, { target: { value: 'مفتاح المكتب' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls[0]).toMatchObject({ url: '/api/employees/sara/assets', body: { kind: 'Key', name: 'مفتاح المكتب', identifier: null } })

    await act(async () => fireEvent.click(within(held).getByRole('button', { name: 'استلام لابتوب Dell' })))
    dialog = screen.getByRole('dialog', { name: 'استلام لابتوب Dell' })
    fireEvent.change(within(dialog).getByLabelText('ملاحظة'), { target: { value: 'رجع سليم' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'استلام' })))
    expect(calls[1]).toEqual({ url: '/api/employee-assets/a1/return', body: { note: 'رجع سليم' } })

    expect(screen.getByText('ما في إجراءات مغادرة لهالموظف.')).toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'بدء إجراءات المغادرة' })))
    dialog = screen.getByRole('dialog', { name: 'مغادرة سارة الأحمد' })
    fireEvent.change(within(dialog).getByLabelText('آخر يوم عمل'), { target: { value: '2026-12-31' } })
    fireEvent.change(within(dialog).getByLabelText('السبب'), { target: { value: 'استقالة' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'بدء إجراءات المغادرة' })))
    expect(calls[2]).toEqual({ url: '/api/employees/sara/departure', body: { lastDay: '2026-12-31', reason: 'استقالة' } })
  })

  it('shows what is left to settle and keeps closing locked until then', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, departure) })
    await renderApp('/employees/sara')

    const card = (await screen.findByRole('heading', { name: 'المغادرة' }, slow)).closest('section')!
    expect(within(card).getByText('بانتظار قرار الإدارة')).toBeInTheDocument()
    expect(within(card).getByText('قطعة عهدة واحدة لسا عنده')).toBeInTheDocument()
    expect(within(card).getByText('مهمة مفتوحة واحدة')).toBeInTheDocument()
    expect(within(card).getByText('ما في عهدة مالية باسمه')).toBeInTheDocument()
    expect(within(card).getByRole('button', { name: 'إغلاق المغادرة' })).toBeDisabled()
    expect(within(card).queryByRole('button', { name: 'بدء إجراءات المغادرة' })).not.toBeInTheDocument()

    // A handover needs its end day, and lends only what was ticked.
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'قرار الإدارة على الحساب' })))
    let dialog = screen.getByRole('dialog', { name: 'قرار الإدارة على الحساب' })
    fireEvent.click(within(dialog).getByRole('radio', { name: 'تسليم مؤقت بنطاق ضيق' }))
    const until = within(dialog).getByLabelText('التسليم بينتهي آخر يوم')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'اعتمد القرار' })))
    expect(until).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(until, { target: { value: '2026-12-31' } })
    fireEvent.click(within(dialog).getAllByRole('checkbox')[0])
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'اعتمد القرار' })))
    expect(calls[0]).toMatchObject({
      url: '/api/departures/dep1/decide',
      body: { decision: 'Handover', permissions: ['applications.route'], note: null },
    })
    expect((calls[0].body as { handoverUntil: string }).handoverUntil).toBe('2026-12-31T20:59:59.000Z')

    // Open tasks go to someone else, never back to the one leaving.
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'نقل المهام المفتوحة' })))
    dialog = screen.getByRole('dialog', { name: 'نقل المهام المفتوحة' })
    const successor = within(dialog).getByLabelText('المهام بتروح لـ')
    expect(await within(successor).findByRole('option', { name: 'عمر حداد' })).toBeInTheDocument()
    expect(within(successor).queryByRole('option', { name: 'سارة الأحمد' })).not.toBeInTheDocument()
    fireEvent.change(successor, { target: { value: 'u-omar' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'انقل المهام' })))
    expect(calls[1]).toEqual({ url: '/api/departures/dep1/reassign-tasks', body: { toUserId: 'u-omar' } })

    // Cancelling asks why.
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'إلغاء المغادرة' })))
    dialog = screen.getByRole('dialog', { name: 'إلغاء المغادرة' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ألغِ المغادرة' })))
    expect(within(dialog).getByRole('textbox', { name: 'سبب الإلغاء' })).toHaveAccessibleDescription('هالحقل لازم.')
    expect(calls).toHaveLength(2)
  })

  it('closes a settled departure after the decision, with the settlement note', async () => {
    const calls: Call[] = []
    const settled: DepartureView = {
      ...departure,
      decision: 'Handover',
      handoverUntil: '2026-12-31T20:59:59Z',
      handoverPermissions: ['applications.route'],
      checklist: { assetsHeld: [], openTasks: [], cashLocations: [], extraPermissions: 2, students: 0, owesCompany: 0, owedByThem: [], owedToThem: [], settled: true },
    }
    mockApi({ signedIn: admin, routes: routes(calls, settled, []) })
    await renderApp('/employees/sara')

    const card = (await screen.findByRole('heading', { name: 'المغادرة' }, slow)).closest('section')!
    expect(within(card).getByText(/تسليم بنطاق ضيق لحد/)).toBeInTheDocument()
    expect(within(card).getByText('معه صلاحيتين إضافيتين بينلغوا عند الإغلاق.')).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'نقل المهام المفتوحة' })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'إغلاق المغادرة' })))
    const dialog = screen.getByRole('dialog', { name: 'إغلاق المغادرة' })
    fireEvent.change(within(dialog).getByLabelText('ملاحظة التصفية'), { target: { value: 'استلم مستحقاته' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أغلق المغادرة' })))
    expect(calls[0]).toEqual({ url: '/api/departures/dep1/complete', body: { note: 'استلم مستحقاته' } })
  })

  it('holds the close on what they owe the company, and leaves letting them go owing to the CEO, in writing', async () => {
    const owing: DepartureView = {
      ...departure,
      decision: 'Stop',
      checklist: {
        assetsHeld: [], openTasks: [], cashLocations: [], extraPermissions: 0, students: 0, owesCompany: 1,
        owedByThem: [{ id: 'adv1', reason: 'سلفة على الراتب', balance: 300, currency: 'USD', dueOn: null }],
        owedToThem: [{ id: 'pay1', reason: 'Payroll 2026-11', balance: 120, currency: 'USD', dueOn: null }],
        settled: false,
      },
    }
    // The deputy sees it all and can't close.
    const deputy = { ...admin, permissions: admin.permissions!.filter((p) => p !== 'payroll.approve') }
    mockApi({ signedIn: deputy, routes: routes([], owing, []) })
    const first = await renderApp('/employees/sara')
    let card = (await screen.findByRole('heading', { name: 'المغادرة' }, slow)).closest('section')!
    expect(within(card).getByText('ذمة أو سلفة واحدة عليه للشركة')).toBeInTheDocument()
    expect(within(card).getByRole('link', { name: 'سلفة على الراتب' })).toHaveAttribute('href', '/treasury/obligations/adv1')
    expect(within(card).getByRole('link', { name: 'Payroll 2026-11' })).toHaveAttribute('href', '/treasury/obligations/pay1')
    expect(within(card).getByRole('button', { name: 'إغلاق المغادرة' })).toBeDisabled()
    first.unmount()
    vi.unstubAllGlobals()

    // The CEO can, once the agreement is written down.
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, owing, []) })
    await renderApp('/employees/sara')
    card = (await screen.findByRole('heading', { name: 'المغادرة' }, slow)).closest('section')!
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'إغلاق المغادرة' })))
    const dialog = screen.getByRole('dialog', { name: 'إغلاق المغادرة' })
    expect(within(dialog).getByRole('note')).toHaveTextContent('الذمة بتضل مفتوحة بالخزنة باسمه')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أغلق المغادرة' })))
    const note = within(dialog).getByRole('textbox', { name: 'ملاحظة التصفية' })
    expect(note).toHaveAccessibleDescription('هالحقل لازم.')
    expect(calls).toHaveLength(0)
    fireEvent.change(note, { target: { value: 'بيدفعها على قسطين' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أغلق المغادرة' })))
    expect(calls[0]).toEqual({ url: '/api/departures/dep1/complete', body: { note: 'بيدفعها على قسطين' } })
  })

  it('hands their students on to someone else', async () => {
    const calls: Call[] = []
    const people: Route = (url) => (url.includes('/tasks/assignees') ? json([{ id: 'u9', name: 'ليلى' }]) : undefined)
    mockApi({ signedIn: admin, routes: [people, ...routes(calls, departure)] })
    await renderApp('/employees/sara')

    const card = (await screen.findByRole('heading', { name: 'المغادرة' }, slow)).closest('section')!
    expect(within(card).getByText('3 طلاب باسمه')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'نقل الطلاب' })))
    const dialog = screen.getByRole('dialog', { name: 'نقل الطلاب' })
    await within(dialog).findByRole('option', { name: 'ليلى' })
    fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: 'u9' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'انقل الطلاب' })))
    expect(calls[0]).toEqual({ url: '/api/departures/dep1/reassign-students', body: { toUserId: 'u9' } })
  })

  it("leaves a manager's leaving to the CEO: the deputy only moves the work on", async () => {
    const deputy = { ...admin, id: '9', position: 'Deputy' as const, permissions: admin.permissions!.filter((p) => p !== 'users.manage_managers') }
    const record: Route = (url) => (url.endsWith('/employees/sara') ? json({ ...profile, canHandleLeaving: false }) : undefined)
    mockApi({ signedIn: deputy, routes: [record, ...routes([], departure)] })
    await renderApp('/employees/sara')

    const card = (await screen.findByRole('heading', { name: 'المغادرة' }, slow)).closest('section')!
    expect(within(card).getByText('بانتظار قرار الإدارة')).toBeInTheDocument()
    expect(within(card).getByText('مغادرة مدير أو حدا من الإدارة بيتابعها المدير التنفيذي.')).toBeInTheDocument()
    for (const name of ['قرار الإدارة على الحساب', 'إغلاق المغادرة', 'إلغاء المغادرة', 'بدء إجراءات المغادرة'])
      expect(within(card).queryByRole('button', { name })).not.toBeInTheDocument()
    expect(within(card).getByRole('button', { name: 'نقل المهام المفتوحة' })).toBeInTheDocument()
  })

  it("doesn't let anyone start their own leaving or confirm what they gave back", async () => {
    const record: Route = (url) =>
      url.endsWith('/employees/sara') ? json({ ...profile, userId: admin.id, canHandleLeaving: false }) : undefined
    mockApi({ signedIn: admin, routes: [record, ...routes([], null)] })
    await renderApp('/employees/sara')

    const held = (await screen.findByRole('heading', { name: 'العهدة: أجهزة وحسابات ومفاتيح' }, slow)).closest('section')!
    expect(await within(held).findByText('لابتوب Dell')).toBeInTheDocument()
    expect(within(held).queryByRole('button', { name: 'استلام لابتوب Dell' })).not.toBeInTheDocument()
    expect(await screen.findByText('مغادرتك بيتابعها حدا غيرك من الإدارة.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'بدء إجراءات المغادرة' })).not.toBeInTheDocument()
  })
})
