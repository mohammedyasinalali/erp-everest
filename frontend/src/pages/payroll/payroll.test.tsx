import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { ApprovalsView, ItemRow, MonthView, PayslipView } from '../../payroll/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

type Call = { url: string; method: string; body: unknown }

// The spec's own made-up figures (R09-02): 3100 for a 31-day month, from the 17th, is 1500 for 15 days.
const item = (over: Partial<ItemRow>): ItemRow => ({
  id: 'i1',
  employeeId: 'e1',
  employee: 'موظف تجريبي',
  month: '2026-10-01',
  kind: 'Overtime',
  amount: 200,
  currency: 'USD',
  note: 'ساعات إضافية',
  approval: 'Pending',
  disputed: false,
  disputeNote: null,
  createdBy: 'النائب',
  decisionNote: null,
  payslipId: null,
  canDecide: (over.approval ?? 'Pending') === 'Pending',
  calculation: null,
  canRefuse: false,
  ...over,
})

const month: MonthView = {
  month: '2026-10-01',
  today: '2026-11-16',
  closed: false,
  closedAt: null,
  closedBy: null,
  cannotClose: null,
  lastClosed: null,
  rows: [
    { employeeId: 'e1', employee: 'موظف تجريبي', department: 'Admissions', currency: 'USD', daysInMonth: 31, paidDays: 15, gross: 1500, deductions: 0,
      net: 1500, payslipId: null, dueOn: null, paid: null, problem: null, contractWaiting: false },
    { employeeId: 'e2', employee: 'بلا عقد', department: 'Sales', currency: null, daysInMonth: 31, paidDays: 0, gross: 0, deductions: 0, net: 0,
      payslipId: null, dueOn: null, paid: null, problem: 'no_contract', contractWaiting: false },
  ],
  // Nothing in it waits for the CEO, or it couldn't be closed: the overtime is approved, the incentive only contested.
  items: [
    item({ approval: 'Approved' }),
    item({ id: 'i2', kind: 'Incentive', amount: 500, approval: 'Approved', disputed: true, disputeNote: 'الهدف محل خلاف' }),
  ],
}

const payslip: PayslipView = {
  id: 'p1',
  employeeId: 'e1',
  employee: 'موظف تجريبي',
  jobTitle: 'موظف',
  department: 'Admissions',
  month: '2026-10-01',
  currency: 'USD',
  daysInMonth: 31,
  paidDays: 15,
  lines: [{ kind: 'Salary', amount: 1500, days: 15, from: '2026-10-17', to: '2026-10-31', monthlyAmount: 3100, itemId: null, note: null }],
  gross: 1500,
  deductions: 0,
  net: 1500,
  dueOn: '2026-11-05',
  paid: 900,
  left: 600,
  adjustments: [],
}

function routes(calls: Call[]): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/payroll')) return undefined
      calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      if (url.includes('/api/payroll/months/2026-10/close')) return json({ ...month, closed: true })
      if (url.includes('/api/payroll/months/2026-10')) return json(month)
      if (url.includes('/api/payroll/payslips/p1')) return json(payslip)
      if (url.endsWith('/api/payroll/employees/e1/contracts')) return json([])
      if (url.endsWith('/api/payroll/employees/e1'))
        return json({ id: 'e1', fullName: 'موظف تجريبي', jobTitle: 'محاسب', department: 'Finance', hiredOn: '2026-01-04' })
      if (url.includes('/api/payroll/approvals')) return json({ contracts: [], items: [item({})], adjustments: [] } satisfies ApprovalsView)
      if (url.includes('/decide')) return json(item({ approval: 'Approved' }))
      return undefined
    },
  ]
}

describe('Payroll', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the month on its actual days, holds contested items out, and closes it', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/payroll?month=2026-10')

    const [rows] = await screen.findAllByRole('table', {}, { timeout: 5000 })
    expect(within(rows).getByText('15 من 31 يوم')).toBeInTheDocument()
    expect(within(rows).getByText('ما في عقد معتمد')).toBeInTheDocument()
    expect(screen.getByText('محل خلاف')).toBeInTheDocument()
    // What's contested isn't paid with the month: it moves on when the month closes.
    expect(screen.getByText(/بند واحد محل خلاف ما بيندفع مع هالشهر: بينتقل للشهر الجاي/)).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /سكّر تشرين الأول/ }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/رح ينعمل كشف راتب واحد/)).toBeInTheDocument()
    // Nobody is left out without a word: whoever gets no payslip is named before the close.
    expect(within(dialog).getByText(/ما رح ينعمل كشف لـ بلا عقد/)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'سكّر الشهر' }))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/payroll/months/2026-10/close'))).toBe(true))
  })

  it('does not close over a contract that waits for the CEO, and lets only who may refuse a contested item', async () => {
    const waiting: MonthView = {
      ...month,
      cannotClose: 'contract_pending',
      rows: [month.rows[0], { ...month.rows[1], contractWaiting: true }],
      items: [
        item({ id: 'i2', kind: 'Incentive', amount: 500, approval: 'Approved', disputed: true, disputeNote: 'الهدف محل خلاف', canRefuse: true }),
        item({ id: 'i3', kind: 'Deduction', amount: 50, approval: 'Approved', disputed: true, disputeNote: 'الخصم محل خلاف' }),
      ],
    }
    const calls: Call[] = []
    const held: Route = (url) => (url.includes('/api/payroll/months/2026-10') ? json(waiting) : undefined)
    mockApi({ signedIn: admin, routes: [held, ...routes(calls)] })
    await renderApp('/payroll?month=2026-10')

    // It says whose contract is in the way, on the row and in the reason, and the month can't be closed.
    const [rows] = await screen.findAllByRole('table', {}, { timeout: 5000 })
    expect(within(rows).getByText('العقد بيستنى موافقة')).toBeInTheDocument()
    expect(screen.getByText(/في نسخة عقد لسا بتستنى موافقة المدير التنفيذي: بلا عقد\./)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /سكّر تشرين الأول/ })).toBeDisabled()

    // A dispute ends against an approved item only for who the server says may refuse it, and nobody approves it twice.
    expect(screen.queryByRole('button', { name: 'ارفض · موظف تجريبي · خصم' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'وافق · موظف تجريبي · حافز' })).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'ارفض · موظف تجريبي · حافز' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'السبب' }), { target: { value: 'الهدف ما تحقق' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'ارفض' }))
    await waitFor(() =>
      expect(calls.find((c) => c.url.includes('/payroll/items/i2/decide'))?.body).toEqual({ approve: false, note: 'الهدف ما تحقق' }),
    )
  })

  it('says under each field of a new item what is wrong', async () => {
    const calls: Call[] = []
    const refuse: Route = (url, method) =>
      method === 'POST' && url.endsWith('/api/payroll/items') ? json({ status: 409, code: 'no_contract' }, 409) : undefined
    mockApi({ signedIn: admin, routes: [refuse, ...routes(calls)] })
    await renderApp('/payroll?month=2026-10')

    fireEvent.click(await screen.findByRole('button', { name: 'زيد بند' }, { timeout: 5000 }))
    const dialog = await screen.findByRole('dialog')
    const employee = within(dialog).getByLabelText('الموظف')
    const amount = within(dialog).getByLabelText('المبلغ USD')
    const note = within(dialog).getByLabelText('شو هو')
    fireEvent.change(amount, { target: { value: '1,000' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' }))
    expect(amount).toHaveAccessibleDescription(/^اكتب مبلغ أكبر من صفر/)
    expect(note).toHaveAccessibleDescription('هالحقل لازم.')
    expect(employee).toBeValid()

    fireEvent.change(amount, { target: { value: '1000' } })
    fireEvent.change(note, { target: { value: 'ساعات' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' }))
    await waitFor(() => expect(employee).toHaveAccessibleDescription('ما في عقد معتمد لهالشهر.'))
  })

  it('writes a management contract with its share, and asks the profit instead of an amount for the share', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/payroll/employees/e1')
    fireEvent.click(await screen.findByRole('button', { name: 'نسخة عقد جديدة' }))
    const contract = screen.getByRole('dialog')
    const type = (name: string | RegExp, value: string) => fireEvent.change(within(contract).getByRole('textbox', { name }), { target: { value } })
    type(/الراتب الشهري/, '3000')
    fireEvent.click(within(contract).getByRole('checkbox', { name: /حصة من الربح/ }))
    type('الحصة %', '120')
    type(/من أي ربح/, 'ربح الموسم')
    type(/سحب شهري/, '500')
    fireEvent.click(within(contract).getByRole('button', { name: 'حفظ' }))
    expect(await within(contract).findByText(/اكتب نسبة أكبر من صفر/)).toBeInTheDocument()
    type('الحصة %', '10')
    fireEvent.click(within(contract).getByRole('button', { name: 'حفظ' }))
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'POST')?.body).toMatchObject({
        monthlyAmount: 3000, monthlyDrawing: 500, sharePercent: 10, shareBasis: 'ربح الموسم', guarantee: null,
      }),
    )
  })

  it('opens contracts from payroll alone, and the HR file only for an admin', async () => {
    const given = { ...staff, permissions: ['payroll.manage' as const] }
    mockApi({ signedIn: given, routes: routes([]) })
    await renderApp('/payroll/employees/e1')
    expect(await screen.findByRole('heading', { name: /موظف تجريبي/ }, { timeout: 5000 })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'ملف الموظف' })).not.toBeInTheDocument()
    vi.unstubAllGlobals()

    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/payroll/employees/e1')
    expect(await screen.findByRole('link', { name: 'ملف الموظف' }, { timeout: 5000 })).toHaveAttribute('href', '/employees/e1')
  })

  it('shows an employee their own payslip: paid 900 of 1500 leaves 600', async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/payroll/payslips/p1')

    expect(await screen.findByText(/15 من 31 يوم \(/, {}, { timeout: 5000 })).toBeInTheDocument()
    expect(screen.getByText('$900')).toBeInTheDocument()
    expect(screen.getByText('$600')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'اطبع' })).toBeInTheDocument()
    // Only the management corrects a payslip.
    expect(screen.queryByRole('button', { name: 'تسوية' })).not.toBeInTheDocument()
  })

  it('lets the CEO approve, and refuse only with a reason', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/payroll/approvals')

    fireEvent.click(await screen.findByRole('button', { name: 'ارفض · موظف تجريبي · إضافي' }, { timeout: 5000 }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: 'ارفض' }))
    expect(within(dialog).getByRole('textbox', { name: 'السبب' })).toHaveAccessibleDescription('هالحقل لازم.')
    expect(calls.some((c) => c.url.includes('/decide'))).toBe(false)

    fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء' }))
    fireEvent.click(screen.getByRole('button', { name: 'وافق · موظف تجريبي · إضافي' }))
    await waitFor(() => expect(calls.find((c) => c.url.includes('/payroll/items/i1/decide'))?.body).toEqual({ approve: true }))
  })
})
