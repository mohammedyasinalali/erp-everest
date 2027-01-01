import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import type { AllocationView, BudgetMonthView, BudgetRow, CostCentreRow, LocationRow, TreasuryOverview } from '../../treasury/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const centres: CostCentreRow[] = [
  { id: 'gen', code: 'GEN', name: 'General', department: null, allocationBase: 'AllRegistrations', isActive: true, isGeneral: true },
  { id: 'mkt', code: 'MKT', name: 'Marketing', department: 'Marketing', allocationBase: 'NotAllocated', isActive: true, isGeneral: false },
]

const row = (over: Partial<BudgetRow>): BudgetRow => ({
  costCentreId: 'mkt',
  code: 'MKT',
  name: 'Marketing',
  department: 'Marketing',
  currency: 'USD',
  budgetId: 'b1',
  budget: 1000,
  approvedBy: 'محمد',
  overruns: 0,
  spent: 700,
  committed: 200,
  limit: 1000,
  remaining: 100,
  consumption: 90,
  over: false,
  unbudgeted: false,
  byClass: { Seasonal: 900 },
  pending: null,
  ...over,
})

const month: BudgetMonthView = {
  month: '2026-11-01',
  today: '2026-11-16',
  rows: [
    row({}),
    row({ costCentreId: 'gen', code: 'GEN', name: 'General', department: null, budgetId: null, budget: null, limit: null, remaining: null,
      consumption: null, spent: 300, committed: 0, unbudgeted: true, byClass: { Fixed: 300 },
      pending: { id: 'p1', amount: 2500, note: null, by: 'نائب المدير', at: '2026-11-15T08:00:00Z', canDecide: true } }),
  ],
  overruns: [],
  costCentres: centres,
}

const safe: LocationRow = {
  id: 'safe', name: 'الخزنة الرئيسية', kind: 'Safe', currency: 'USD', holderId: '1', holder: 'محمد', openingBalance: 10000, openedOn: '2026-11-01',
  legacyRef: null, closedOn: null, balance: 7000, incoming: 0, sending: 0, lastCount: null, countedToday: false,
}

const overview: TreasuryOverview = {
  today: '2026-11-16', closedThrough: null,
  liquidity: [{ currency: 'USD', available: 7000, inTransit: 0, heldForOthers: 0, monthlySpending: 3500, months: 2, warning: false, spendingFromBudgets: true }],
  locations: [safe], waiting: [], needsEvidence: [], openDifferences: [], flowsFrom: '2026-11-01', flows: [], spending: null, obligations: [],
}

const allocation: AllocationView = {
  from: '2026-11-01', to: '2026-11-01', currency: 'USD', total: 260, direct: 40, spread: 150, unallocated: 70, balanced: true,
  centres: [
    { costCentreId: 'gen', code: 'GEN', name: 'General', isGeneral: true, allocationBase: 'AllRegistrations', total: 100, direct: 0, spread: 100, unallocated: 0, registrations: 3 },
    { costCentreId: 'mkt', code: 'MKT', name: 'Marketing', isGeneral: false, allocationBase: 'NotAllocated', total: 110, direct: 40, spread: 0, unallocated: 70, registrations: 0 },
  ],
  registrations: [
    { enrollmentId: 'e1', application: 'EVER-000123', student: 'طالب أ', university: 'Medipol', enrolledOn: '2026-11-10', viaAgent: true,
      direct: 40, departments: 0, general: 33.34, total: 73.34 },
  ],
}

function body(init?: RequestInit) {
  if (init?.body instanceof FormData) return Object.fromEntries(init.body.entries())
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function routes(calls: Call[], payment?: () => Response, centre?: () => Response): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/treasury')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/budgets/cost-centres')) return method === 'POST' && centre ? centre() : json(centres)
      if (url.includes('/budgets/allocation')) return json(allocation)
      if (url.includes('/decide')) return new Response(null, { status: 200 })
      if (url.includes('/api/treasury/budgets?')) return json(month)
      if (url.endsWith('/api/treasury')) return json(overview)
      if (url.endsWith('/api/treasury/movements') && method === 'POST') return payment?.() ?? json({}, 201)
      return undefined
    },
  ]
}

const finance: CurrentUser = { ...staff, position: 'FinanceOfficer', permissions: ['treasury.view', 'treasury.record'] }
const ceo: CurrentUser = {
  ...admin,
  permissions: [...(admin.permissions ?? []), 'treasury.view', 'treasury.record', 'treasury.supervise', 'treasury.govern'],
}

describe('Budgets', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows each centre against its budget and lets the CEO approve a proposal', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: ceo, routes: routes(calls) })
    await renderApp('/treasury/budgets?month=2026-11')
    const table = await screen.findByRole('region', { name: 'مراكز التكلفة بهالشهر' }, slow)
    const marketing = within(table).getByText('MKT').closest('tr')!
    expect(marketing).toHaveTextContent('90%')
    expect(marketing).toHaveTextContent('موسمي: ⁨$900⁩')
    const general = within(table).getByText('GEN').closest('tr')!
    expect(general).toHaveTextContent('بلا موازنة')
    // Money inside a sentence is direction-isolated, so "$2,500" can't turn into "2,500$" in Arabic.
    expect(general).toHaveTextContent('مقترحة: ⁨$2,500⁩ من نائب المدير')

    await act(async () => fireEvent.click(within(general).getByRole('button', { name: 'موافقة' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/budgets/p1/decide'))?.body).toEqual({ approve: true, note: null }))
  })

  it('books a payment to a cost centre and says when it passes the budget', async () => {
    const calls: Call[] = []
    const answers = [
      json({ status: 400, errors: { registration: ['No registration has that application code.'] } }, 400),
      json({ title: 'over', status: 409, code: 'over_budget', costCentreId: 'mkt', overBy: 150, currency: 'USD', month: '2026-11-01' }, 409),
    ]
    mockApi({ signedIn: finance, routes: routes(calls, () => answers.shift()!) })
    await renderApp('/treasury')
    expect(await screen.findByText(/المصروف الشهري من موازنات هالشهر، ومن الصرف الفعلي/, {}, slow)).toBeInTheDocument()
    await act(async () => fireEvent.click(await screen.findByRole('button', { name: 'سجّل حركة' }, slow)))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('نوع الحركة'), { target: { value: 'Payment' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('من'), { target: { value: 'safe' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ بالـ USD'), { target: { value: '400' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('ليش ما في إثبات'), { target: { value: 'الفاتورة لاحقاً' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('لمين أو من مين (صاحب الذمة)'), { target: { value: 'مطبعة النور' } }))
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'MKT · Marketing' })).toBeInTheDocument())
    await act(async () => fireEvent.change(within(dialog).getByLabelText('مركز التكلفة'), { target: { value: 'mkt' } }))

    // A centre without its class is caught before sending.
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    const spendingClass = within(dialog).getByRole('combobox', { name: 'نوع المصروف' })
    expect(spendingClass).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(calls.some((c) => c.method === 'POST')).toBe(false)

    await act(async () => fireEvent.change(spendingClass, { target: { value: 'Seasonal' } }))
    const registration = within(dialog).getByLabelText('رمز الطلب (لخدمة طالب)')
    await act(async () => fireEvent.change(registration, { target: { value: 'EVER-999999' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    await waitFor(() => expect(registration).toHaveAccessibleDescription(/^ما في تسجيل بهالرمز/))

    await act(async () => fireEvent.change(registration, { target: { value: 'EVER-000123' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    await waitFor(() =>
      expect(calls.filter((c) => c.method === 'POST').at(-1)?.body).toMatchObject({
        kind: 'Payment', costCentreId: 'mkt', spendingClass: 'Seasonal', registration: 'EVER-000123',
      }),
    )
    const refused = await within(dialog).findByRole('alert')
    expect(refused).toHaveTextContent('بيتجاوز الموازنة بـ ⁨$150⁩')
    // The link opens the overrun request already filled in.
    expect(within(refused).getByRole('link', { name: 'اطلب تفويض تجاوز' })).toHaveAttribute(
      'href',
      '/treasury/budgets?month=2026-11&ask=mkt&currency=USD&amount=150',
    )
  })

  it('takes zero as a budget, and says which amounts it does not take', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: ceo, routes: routes(calls) })
    await renderApp('/treasury/budgets?month=2026-11')
    const set = await screen.findAllByRole('button', { name: 'تحديد موازنة' }, slow)
    await act(async () => fireEvent.click(set[0]))
    const dialog = await screen.findByRole('dialog')
    const amount = dialog.querySelector('[name="amount"]')!
    const save = () => act(async () => fireEvent.submit(dialog.querySelector('form')!))
    fireEvent.change(dialog.querySelector('[name="costCentreId"]')!, { target: { value: 'gen' } })
    fireEvent.change(amount, { target: { value: '7,000' } })
    await save()
    expect(amount).toHaveAccessibleDescription(/اكتب صفر أو أكتر/)

    fireEvent.change(amount, { target: { value: '0' } })
    await save()
    expect(calls).toContainEqual(expect.objectContaining({ method: 'POST', body: expect.objectContaining({ costCentreId: 'gen', amount: 0 }) }))
  })

  it("marks the cost centre's code when another has it", async () => {
    const taken = () => json({ status: 400, errors: { code: ['Another cost centre has this code.'] } }, 400)
    mockApi({ signedIn: ceo, routes: routes([], undefined, taken) })
    await renderApp('/treasury/budgets?month=2026-11')
    const add = await screen.findByRole('button', { name: 'مركز تكلفة جديد' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog')
    const code = within(dialog).getByLabelText('الرمز')
    const name = within(dialog).getByLabelText('الاسم')
    const save = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await save()
    expect(code).toHaveAccessibleDescription('هالحقل لازم.')
    expect(name).toHaveAccessibleDescription('هالحقل لازم.')

    await act(async () => fireEvent.change(code, { target: { value: 'GEN' } }))
    await act(async () => fireEvent.change(name, { target: { value: 'عام' } }))
    await save()
    await waitFor(() => expect(code).toHaveAccessibleDescription('في مركز تاني بنفس الرمز.'))
    expect(name).toBeValid()
  })

  it('opens the overrun request filled in from a refused payment link', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: finance, routes: routes(calls) })
    const { router } = await renderApp('/treasury/budgets?month=2026-11&ask=mkt&currency=EUR&amount=150')
    const dialog = await screen.findByRole('dialog', { name: 'طلب تفويض تجاوز' }, slow)
    await waitFor(() => expect(within(dialog).getByLabelText('مركز التكلفة')).toHaveValue('mkt'))
    expect(within(dialog).getByLabelText('قيمة التجاوز')).toHaveValue('150')
    expect(within(dialog).getByDisplayValue('EUR')).toBeInTheDocument()

    // Closing it takes the request off the address, so a reload doesn't open it again.
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء' })))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(router.state.location.search).toBe('?month=2026-11')
  })

  it('spreads the spending over registrations and shows what has no rule apart', async () => {
    mockApi({ signedIn: finance, routes: routes([]) })
    await renderApp('/treasury/budgets/allocation')
    const byCentre = await screen.findByRole('region', { name: 'حسب مركز التكلفة' }, slow)
    expect(within(byCentre).getByText('MKT').closest('tr')).toHaveTextContent('$70')
    expect(screen.getByText('مصروف أقسام بلا قاعدة توزيع، أو ما في تسجيلات ينوزّع عليها.')).toBeInTheDocument()
    const byRegistration = screen.getByRole('region', { name: 'حسب التسجيل' })
    expect(within(byRegistration).getByText('طالب أ').closest('tr')).toHaveTextContent('$73.34')
  })
})
