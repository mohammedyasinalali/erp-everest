import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AssetRow, DepartureFile, DepartureRow } from '../../departures/types'
import type { EmployeeProfile } from '../../employees/types'
import i18n from '../../i18n'
import { messageText } from '../../notifications/text'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const laptop: AssetRow = {
  id: 'a1',
  employeeId: 'sara',
  kind: 'Device',
  name: 'لابتوب Dell',
  identifier: 'SN-778',
  givenOn: '2026-01-10',
  note: null,
  isHeld: true,
  returnedOn: null,
  returnNote: null,
  returnedTo: null,
}

const key: AssetRow = {
  ...laptop,
  id: 'a2',
  kind: 'Key',
  name: 'مفتاح المكتب',
  identifier: null,
  isHeld: false,
  returnedOn: '2026-11-10',
  returnNote: 'سليم',
  returnedTo: { id: 'h1', name: 'هبة' },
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
  awayToday: null,
  balance: { year: 2026, allowance: 14, taken: 0, pending: 0, remaining: 14 },
  leave: [],
  openDepartureId: null,
}

const file: DepartureFile = {
  id: 'd1',
  employee: { id: 'sara', name: 'سارة الأحمد' },
  jobTitle: 'مستشارة مبيعات',
  department: 'Sales',
  userId: 'u-sara',
  position: 'SalesManager',
  lastDay: '2026-12-31',
  reason: 'استقالة',
  openedBy: { id: 'h1', name: 'هبة' },
  openedAt: '2026-12-01T09:00:00Z',
  status: 'Open',
  decision: 'Pending',
  decidedBy: null,
  decidedAt: null,
  decisionNote: null,
  handoverUntil: null,
  handoverPermissions: [],
  inHandover: false,
  accessBlocked: false,
  handoverOptions: ['grants.view', 'leads.all'],
  maxHandoverDays: 30,
  assets: [laptop, key],
  openTasks: [{ id: 't1', title: 'متابعة عميل', department: 'Sales', dueOn: '2026-12-05', priority: 'Normal' }],
  cashHeld: [],
  blockers: ['decision_pending', 'assets_held', 'tasks_open'],
  closedBy: null,
  closedAt: null,
  settlementNote: null,
  canDecide: true,
}

const row: DepartureRow = {
  id: 'd1',
  employee: file.employee,
  department: 'Sales',
  lastDay: '2026-12-31',
  status: 'Open',
  decision: 'Pending',
  handoverUntil: null,
  accessBlocked: false,
  openedAt: file.openedAt,
  closedAt: null,
}

type Call = { url: string; method: string; body: unknown }

function routes(calls: Call[], current: DepartureFile): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      if (url.endsWith('/assets')) return json(laptop, 201)
      if (url.includes('/employee-assets/')) return json(laptop)
      return json(current, url.endsWith('/departure') ? 201 : 200)
    },
    (url) => (url.endsWith('/employees/sara/assets') ? json([laptop, key]) : undefined),
    (url) => (url.endsWith('/employees/sara') ? json(profile) : undefined),
    (url) => (url.endsWith('/api/departures/d1') ? json(current) : undefined),
    (url) => (/\/api\/departures(\?|$)/.test(url) ? json([row]) : undefined),
    (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: 'u-sara', name: 'سارة الأحمد' }, { id: 'e1', name: 'سامر' }]) : undefined),
  ]
}

describe('Employee custody and the departure file (R09-04)', () => {
  afterEach(() => vi.unstubAllGlobals())

  it("an employee's page lists what they hold, and what was given back stays", async () => {
    const calls: Call[] = []
    mockApi({ signedIn: { ...admin, isHr: true }, routes: routes(calls, file) })
    await renderApp('/employees/sara')

    const card = await screen.findByRole('region', { name: 'العهدة' }, slow)
    expect(within(card).getByText('شي واحد لسا معه')).toBeInTheDocument()
    const held = within(card).getByRole('row', { name: /لابتوب Dell/ })
    expect(within(held).getByText('SN-778')).toBeInTheDocument()
    expect(within(held).getByText('معه')).toBeInTheDocument()
    const returned = within(card).getByRole('row', { name: /مفتاح المكتب/ })
    expect(within(returned).getByText('هبة · سليم')).toBeInTheDocument()
    expect(within(returned).queryByRole('button')).not.toBeInTheDocument()

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: '+ أضف عهدة' })))
    let dialog = screen.getByRole('dialog', { name: 'أضف عهدة' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('اكتب اسم العهدة.')
    fireEvent.change(within(dialog).getByLabelText('النوع'), { target: { value: 'Account' } })
    fireEvent.change(within(dialog).getByLabelText('الاسم'), { target: { value: 'بوابة الجامعة' } })
    fireEvent.change(within(dialog).getByLabelText('تاريخ الاستلام'), { target: { value: '2026-02-01' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    await act(async () => fireEvent.click(within(held).getByRole('button', { name: 'ترجيع لابتوب Dell' })))
    dialog = screen.getByRole('dialog', { name: 'ترجيع لابتوب Dell' })
    fireEvent.change(within(dialog).getByLabelText('تاريخ الترجيع'), { target: { value: '2026-03-01' } })
    fireEvent.change(within(dialog).getByLabelText('ملاحظة'), { target: { value: 'مع الشاحن' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ترجيع' })))

    await waitFor(() =>
      expect(calls).toEqual([
        {
          url: '/api/employees/sara/assets',
          method: 'POST',
          body: { kind: 'Account', name: 'بوابة الجامعة', identifier: null, note: null, givenOn: '2026-02-01' },
        },
        { url: '/api/employee-assets/a1/return', method: 'POST', body: { returnedOn: '2026-03-01', note: 'مع الشاحن' } },
      ]),
    )
  })

  it('leaving starts a departure file instead of marking the employee as left', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: { ...admin, isHr: true }, routes: routes(calls, file) })
    await renderApp('/employees/sara')

    const start = await screen.findByRole('button', { name: 'بدء المغادرة' }, slow)
    await act(async () => fireEvent.click(start))
    const dialog = screen.getByRole('dialog', { name: 'مغادرة سارة الأحمد' })
    fireEvent.change(within(dialog).getByLabelText('آخر يوم دوام'), { target: { value: '2026-12-31' } })
    fireEvent.change(within(dialog).getByLabelText('السبب (اختياري)'), { target: { value: 'استقالة' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'بدء المغادرة' })))

    await waitFor(() =>
      expect(calls).toEqual([{ url: '/api/employees/sara/departure', method: 'POST', body: { lastDay: '2026-12-31', reason: 'استقالة' } }]),
    )
    // Straight to the file, where the management decides.
    expect(await screen.findByRole('region', { name: 'حساب الدخول' }, slow)).toBeInTheDocument()
    // In the menu for HR, and in the page's own trail.
    expect(screen.getAllByRole('link', { name: 'ملفات المغادرة' })).toHaveLength(2)
  })

  it('the management decides on the account, and the file closes only when nothing is left', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: { ...admin, isHr: true }, routes: routes(calls, file) })
    await renderApp('/departures/d1')

    const account = await screen.findByRole('region', { name: 'حساب الدخول' }, slow)
    expect(screen.getByText('بانتظار قرار الإدارة')).toBeInTheDocument()
    const missing = screen.getByRole('region', { name: 'شو ناقص ليتسكر الملف' })
    expect(within(missing).getAllByRole('listitem').map((li) => li.textContent)).toEqual([
      'قرار الإدارة على الحساب',
      'في عهدة لسا ما رجعت',
      'في مهام مفتوحة لسا عليه',
    ])
    expect(screen.getByRole('button', { name: 'سكّر الملف' })).toBeDisabled()

    // A handover: until the end of a day, and only what is ticked.
    await act(async () => fireEvent.click(within(account).getByRole('button', { name: 'تسليم مؤقت' })))
    let dialog = screen.getByRole('dialog', { name: 'تسليم مؤقت لـ سارة الأحمد' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'احفظ التسليم' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('اختار آخر يوم للتسليم.')
    fireEvent.change(within(dialog).getByLabelText('بيضل لآخر يوم'), { target: { value: '2026-12-20' } })
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'عرض المنح' }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'احفظ التسليم' })))

    await act(async () => fireEvent.click(within(account).getByRole('button', { name: 'أوقف الحساب' })))
    dialog = screen.getByRole('dialog', { name: 'إيقاف حساب سارة الأحمد' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أوقف الحساب' })))

    // Cancelling needs its reason.
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'إلغاء المغادرة' })))
    dialog = screen.getByRole('dialog', { name: 'إلغاء مغادرة سارة الأحمد' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء المغادرة' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('اكتب سبب الإلغاء.')
    fireEvent.change(within(dialog).getByLabelText('سبب الإلغاء'), { target: { value: 'سحبت الاستقالة' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء المغادرة' })))

    await waitFor(() => expect(calls).toHaveLength(3))
    expect(calls[0]).toMatchObject({ url: '/api/departures/d1/handover', body: { permissions: ['grants.view'], note: null } })
    expect(new Date((calls[0].body as { until: string }).until).getTime()).toBe(new Date('2026-12-20T23:59:59').getTime())
    expect(calls.slice(1)).toEqual([
      { url: '/api/departures/d1/stop', method: 'POST', body: { note: null } },
      { url: '/api/departures/d1/cancel', method: 'POST', body: { note: 'سحبت الاستقالة' } },
    ])
  })

  it('HR hands the open tasks over but leaves the decision to the management', async () => {
    const calls: Call[] = []
    const hr = { ...staff, isHr: true }
    mockApi({ signedIn: hr, routes: routes(calls, { ...file, canDecide: false }) })
    await renderApp('/departures')

    const link = await screen.findByRole('link', { name: 'سارة الأحمد' }, slow)
    await act(async () => fireEvent.click(link))
    const account = await screen.findByRole('region', { name: 'حساب الدخول' }, slow)
    expect(within(account).queryByRole('button')).not.toBeInTheDocument()
    expect(within(account).getByText('القرار للإدارة (المدير التنفيذي أو نائبه).')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'سكّر الملف' })).not.toBeInTheDocument()

    const tasks = screen.getByRole('region', { name: 'مهام مفتوحة عليه' })
    expect(within(tasks).getByText('متابعة عميل')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(tasks).getByRole('button', { name: 'انقل المهام' })))
    const dialog = screen.getByRole('dialog', { name: 'نقل مهام سارة الأحمد' })
    await within(dialog).findByRole('option', { name: 'سامر' })
    // Never back to the one who is leaving.
    expect(within(dialog).queryByRole('option', { name: 'سارة الأحمد' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'انقل المهام' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('اختار لمين بتنتقل المهام.')
    fireEvent.change(within(dialog).getByLabelText('لمين'), { target: { value: 'e1' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'انقل المهام' })))

    await waitFor(() => expect(calls).toEqual([{ url: '/api/departures/d1/tasks/reassign', method: 'POST', body: { toUserId: 'e1' } }]))
  })

  it('a finished file reads as history, and the menu is only for HR', async () => {
    const done: DepartureFile = {
      ...file,
      status: 'Completed',
      decision: 'Stop',
      blockers: [],
      openTasks: [],
      canDecide: false,
      closedBy: { id: '1', name: 'محمد' },
      closedAt: '2026-12-31T15:00:00Z',
      settlementNote: 'تمت التصفية',
    }
    mockApi({ signedIn: staff, routes: routes([], done) })
    await renderApp('/departures/d1')

    expect(await screen.findByText('انتهت المغادرة', {}, slow)).toBeInTheDocument()
    expect(screen.getByText(/تمت التصفية/)).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'شو ناقص ليتسكر الملف' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'أوقف الحساب' })).not.toBeInTheDocument()
    // Only the page's own trail: the menu doesn't offer it to someone outside HR.
    expect(screen.getAllByRole('link', { name: 'ملفات المغادرة' })).toHaveLength(1)
  })

  it('notifications tell the management, HR and the one leaving in their own words', () => {
    const t = i18n.getFixedT('ar')
    expect(messageText(t, 'DepartureOpened', { employee: 'سارة', date: '2026-12-31' }, 'ar')).toContain('سارة عم يغادر')
    expect(messageText(t, 'DepartureDecided', { employee: 'سارة', decision: 'Stop' }, 'ar')).toBe('انوقف حساب سارة بقرار الإدارة')
    const mine = messageText(t, 'DepartureDecided', { employee: 'سارة', decision: 'Handover', mine: 'true', until: '2026-12-20T20:59:59Z' }, 'ar')
    expect(mine).toContain('حسابك بيضل شغّال بصلاحيات محدودة')
    expect(messageText(t, 'DepartureTasksHandedOver', { employee: 'سارة', count: '2' }, 'ar')).toBe('انتقلت إلك مهمتين من سارة')
    expect(messageText(i18n.getFixedT('en'), 'DepartureTasksHandedOver', { employee: 'Sara', count: '1' }, 'en')).toBe(
      '1 task was handed to you from Sara',
    )
  })
})
