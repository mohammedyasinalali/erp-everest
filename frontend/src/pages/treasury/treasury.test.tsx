import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import type { LocationRow, LocationView, MineView, MovementRow, ObligationRow, TreasuryOverview } from '../../treasury/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const location = (over: Partial<LocationRow>): LocationRow => ({
  id: 'safe',
  name: 'الخزنة الرئيسية',
  kind: 'Safe',
  currency: 'USD',
  holderId: '1',
  holder: 'محمد',
  openingBalance: 10000,
  openedOn: '2026-11-01',
  legacyRef: null,
  closedOn: null,
  balance: 7000,
  incoming: 0,
  sending: 3000,
  lastCount: null,
  countedToday: false,
  ...over,
})

const safe = location({})
const custody = location({ id: 'custody', name: 'عهدة سارة', kind: 'Custody', holderId: '2', holder: 'سارة', openingBalance: 0, balance: 0, incoming: 3000, sending: 0 })

const transfer: MovementRow = {
  id: 'm1',
  kind: 'Transfer',
  status: 'InTransit',
  fromId: 'safe',
  from: 'الخزنة الرئيسية',
  toId: 'custody',
  to: 'عهدة سارة',
  amount: 3000,
  currency: 'USD',
  toAmount: null,
  toCurrency: 'USD',
  usdRate: 1,
  usdEquivalent: 3000,
  operationOn: '2026-11-16',
  recordedAt: '2026-11-16T08:00:00Z',
  recordedBy: 'محمد',
  recordedById: '1',
  counterparty: null,
  actualRecipient: null,
  description: null,
  evidenceFileId: null,
  exceptionReason: 'تسليم باليد',
  needsEvidence: true,
  declineReason: null,
  reversalOfId: null,
  reversedById: null,
}

const owed = (over: Partial<ObligationRow>): ObligationRow => ({
  id: 'o', kind: 'Debt', direction: 'OwedByUs', partyKind: 'Other', partyId: null, partyName: '', amount: 300, currency: 'USD', settled: 0,
  balance: 300, status: 'Open', openedOn: '2026-11-01', dueOn: null, daysOverdue: null, reason: 'دين', legacyRef: null, originMovementId: null,
  originKind: null, createdBy: null, cancelReason: null, isCommission: false, ...over,
})

const overview: TreasuryOverview = {
  today: '2026-11-16',
  closedThrough: null,
  liquidity: [{ currency: 'USD', available: 40000, inTransit: 3000, heldForOthers: 7000, monthlySpending: 25000, months: 1.6, warning: true }],
  locations: [safe, custody],
  waiting: [transfer],
  needsEvidence: [],
  openDifferences: [],
  flowsFrom: '2026-11-01',
  flows: [{ currency: 'USD', in: 1000, out: 250 }],
  spending: { version: 1, monthly: { USD: 25000 }, setBy: 'محمد', setAt: '2026-11-15T08:00:00Z' },
  obligations: [{ direction: 'OwedToUs', kind: 'Advance', currency: 'USD', balance: 15500, count: 1, overdue: 0 }],
}

function body(init?: RequestInit) {
  if (init?.body instanceof FormData) return Object.fromEntries(init.body.entries())
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function routes(calls: Call[], onPost?: (url: string) => Response | undefined): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/treasury')) return undefined
      calls.push({ url, method, body: body(init) })
      const answer = method === 'POST' ? onPost?.(url) : undefined
      if (answer) return answer
      if (url.endsWith('/api/treasury')) return json(overview)
      if (url.includes('/budgets/cost-centres')) {
        return json([{ id: 'gen', code: 'GEN', name: 'General', department: null, allocationBase: 'NotAllocated', isActive: true, isGeneral: true }])
      }
      if (url.includes('/treasury/obligations?')) {
        return json({ totals: [], items: [
          owed({ id: 'print', partyName: 'المطبعة', reason: 'بروشورات' }),
          owed({ id: 'share', partyName: 'وكيل أ', partyKind: 'Agent', isCommission: true }),
          owed({ id: 'eur', partyName: 'مكتب', currency: 'EUR' }),
        ] })
      }
      if (url.includes('/treasury/holders')) return json([{ id: '2', name: 'سارة' }])
      if (url.includes('/treasury/parties')) return json([{ id: 'agent-a', name: 'وكيل أ' }])
      if (url.endsWith('/api/treasury/mine')) return json({ locations: [custody], incoming: [transfer] } satisfies MineView)
      if (url.includes('/locations/custody/counts')) {
        return json({ id: 'c1', locationId: 'custody', location: 'عهدة سارة', currency: 'USD', countedOn: '2026-11-16', countedAt: '', by: 'سارة',
          expected: 10000, counted: 9950, difference: -50, status: 'Open', resolution: null }, 201)
      }
      if (url.includes('/locations/custody')) {
        return json({ location: custody, movements: [transfer], counts: [], today: '2026-11-16', closedThrough: null } satisfies LocationView)
      }
      if (url.includes('/confirm')) return json({ ...transfer, status: 'Posted' })
      if (url.endsWith('/api/treasury/movements') && method === 'POST') return json({ ...transfer, kind: 'Payment' }, 201)
      return undefined
    },
  ]
}

describe('Treasury', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows liquidity against the approved spending and what is on its way', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/treasury')
    const liquidity = await screen.findByRole('region', { name: 'السيولة' }, slow)
    expect(liquidity).toHaveTextContent('$40,000')
    expect(liquidity).toHaveTextContent('بيكفي 1.6 شهر من المصروف المعتمد · أقل من شهرين')
    expect(liquidity).toHaveTextContent('مو محسوب: بالطريق $3,000 · أمانات للغير $7,000')
    expect(screen.getByRole('link', { name: 'عهدة سارة' })).toHaveAttribute('href', '/treasury/locations/custody')
    expect(screen.getByText(/ما انجردت اليوم/)).toBeInTheDocument()
    const waiting = screen.getByRole('region', { name: 'بالطريق أو بيستنى موافقة' })
    expect(within(waiting).getByText('بالطريق')).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'دفعات ما عاد معروف لشو' })).not.toBeInTheDocument()
    // Internal moves aren't company money in or out.
    expect(screen.getByText('داخل $1,000 · طالع $250')).toBeInTheDocument()
  })

  it('lists the payments that no longer say what they are for, with what can be done about each', async () => {
    const payment: MovementRow = {
      ...transfer, id: 'p9', kind: 'Payment', status: 'Posted', toId: null, to: null, amount: 300, usdEquivalent: 300,
      counterparty: 'عمر الشامي', description: 'Advance for installment 1', needsEvidence: false, exceptionReason: null, free: 200,
    }
    const withFree: Route = (url) => (url.endsWith('/api/treasury') ? json({ ...overview, freePayments: [payment] }) : undefined)
    mockApi({ signedIn: admin, routes: [withFree, ...routes([])] })
    await renderApp('/treasury')
    const free = await screen.findByRole('region', { name: 'دفعات ما عاد معروف لشو' }, slow)
    expect(free).toHaveTextContent('عمر الشامي')
    expect(free).toHaveTextContent('⁨$200⁩ منها مو محسوبة على شي')
    // Finance sets it against something again; the deputy or the CEO reverses it if the money came back.
    expect(within(free).getByRole('button', { name: 'سلفة أو ذمة منها' })).toBeInTheDocument()
    expect(within(free).getByRole('button', { name: 'قيد عكسي' })).toBeInTheDocument()
  })

  it('records a payment with the reason there is no proof, and never more than the location holds', async () => {
    const calls: Call[] = []
    const answers = [json({ status: 400, errors: { counterparty: ['Say who the payment is to.'] } }, 400)]
    mockApi({ signedIn: admin, routes: routes(calls, () => answers.shift()) })
    await renderApp('/treasury')
    await screen.findByRole('region', { name: 'السيولة' }, slow)
    await act(async () => fireEvent.click(await screen.findByRole('button', { name: 'سجّل حركة' }, slow)))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('نوع الحركة'), { target: { value: 'Payment' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('من'), { target: { value: 'safe' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ بالـ USD'), { target: { value: '8000' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('ليش ما في إثبات'), { target: { value: 'الإيصال لاحقاً' } }))
    // Spending is always booked to a cost centre.
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    const amount = within(dialog).getByRole('textbox', { name: 'المبلغ بالـ USD' })
    const centre = within(dialog).getByRole('combobox', { name: 'مركز التكلفة' })
    const spendingClass = within(dialog).getByRole('combobox', { name: 'نوع المصروف' })
    // Money that goes out names who it is to.
    const paidTo = within(dialog).getByRole('textbox', { name: 'لمين أو من مين (صاحب الذمة)' })
    // Every wrong field says its own, at once.
    expect(paidTo).toHaveAccessibleDescription('هالحقل لازم.')
    expect(centre).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(spendingClass).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(amount).toHaveAccessibleDescription(/المكان فيه بس \$7,000/)
    // Spaces name nobody.
    await act(async () => fireEvent.change(paidTo, { target: { value: '   ' } }))
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'GEN · General' })).toBeInTheDocument())
    await act(async () => fireEvent.change(centre, { target: { value: 'gen' } }))
    await act(async () => fireEvent.change(spendingClass, { target: { value: 'Variable' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    expect(centre).toBeValid()
    expect(paidTo).toHaveAccessibleDescription('هالحقل لازم.')
    expect(amount).toHaveAccessibleDescription(/المكان فيه بس \$7,000/)
    expect(calls.some((c) => c.method === 'POST')).toBe(false)

    await act(async () => fireEvent.change(paidTo, { target: { value: '.' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('مين استلم فعلياً'), { target: { value: 'سائق المطبعة' } }))
    await act(async () => fireEvent.change(amount, { target: { value: '250' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    // What the API refuses about it is said under the same field, in words.
    await waitFor(() => expect(paidTo).toHaveAccessibleDescription('اكتب لمين الدفعة.'))
    await act(async () => fireEvent.change(paidTo, { target: { value: ' مطبعة النور ' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    await waitFor(() =>
      expect(calls.filter((c) => c.method === 'POST').at(-1)?.body).toMatchObject({
        kind: 'Payment', fromId: 'safe', amount: '250', exceptionReason: 'الإيصال لاحقاً', operationOn: '2026-11-16', costCentreId: 'gen',
        spendingClass: 'Variable', counterparty: 'مطبعة النور', actualRecipient: 'سائق المطبعة',
      }),
    )
  })

  it('pays a debt or hands out an advance without counting it as spending', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/treasury')
    await screen.findByRole('region', { name: 'السيولة' }, slow)
    const start = async (amount: string) => {
      await act(async () => fireEvent.click(await screen.findByRole('button', { name: 'سجّل حركة' }, slow)))
      const dialog = screen.getByRole('dialog')
      await act(async () => fireEvent.change(within(dialog).getByLabelText('نوع الحركة'), { target: { value: 'Payment' } }))
      await act(async () => fireEvent.change(within(dialog).getByLabelText('من'), { target: { value: 'safe' } }))
      await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ بالـ USD'), { target: { value: amount } }))
      await act(async () => fireEvent.change(within(dialog).getByLabelText('ليش ما في إثبات'), { target: { value: 'لاحقاً' } }))
      return dialog
    }
    const save = (dialog: HTMLElement) => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل' })))
    const sent = () => calls.filter((c) => c.method === 'POST').map((c) => c.body)

    let dialog = await start('400')
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'سداد دين علينا' })))
    expect(within(dialog).queryByLabelText('مركز التكلفة')).not.toBeInTheDocument()
    // It is to whoever is owed the debt: nobody types the name again, only who took it in hand when that is someone else.
    expect(within(dialog).queryByLabelText('لمين أو من مين (صاحب الذمة)')).not.toBeInTheDocument()
    await act(async () => fireEvent.change(within(dialog).getByLabelText('مين استلم فعلياً'), { target: { value: 'ابن صاحب المطبعة' } }))
    await waitFor(() => expect(within(dialog).getByRole('option', { name: /المطبعة/ })).toBeInTheDocument())
    // Not an agent's commission, which the CEO pays from the agent's page, and not another currency.
    expect(within(dialog).queryByRole('option', { name: /وكيل أ/ })).not.toBeInTheDocument()
    expect(within(dialog).queryByRole('option', { name: /مكتب/ })).not.toBeInTheDocument()
    await act(async () => fireEvent.change(within(dialog).getByLabelText(/^الدين/), { target: { value: 'print' } }))
    await save(dialog)
    const amount = within(dialog).getByRole('textbox', { name: 'المبلغ بالـ USD' })
    expect(amount).toHaveAccessibleDescription('الدين باقي منه $300 بس.')
    await act(async () => fireEvent.change(amount, { target: { value: '300' } }))
    await save(dialog)
    await waitFor(() => expect(sent()).toHaveLength(1))
    expect(sent()[0]).toMatchObject({ kind: 'Payment', amount: '300', settlesId: 'print', actualRecipient: 'ابن صاحب المطبعة' })
    expect(sent()[0]).not.toHaveProperty('costCentreId')
    expect(sent()[0]).not.toHaveProperty('counterparty')

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    dialog = await start('1000')
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'سلفة' })))
    expect(within(dialog).queryByLabelText('لمين أو من مين (صاحب الذمة)')).not.toBeInTheDocument()
    await save(dialog)
    const party = within(dialog).getByRole('combobox', { name: 'صاحب الذمة' })
    expect(party).toHaveAccessibleDescription('اختار من الخيارات.')
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'وكيل أ' })).toBeInTheDocument())
    await act(async () => fireEvent.change(party, { target: { value: 'agent-a' } }))
    await save(dialog)
    await waitFor(() => expect(sent()).toHaveLength(2))
    expect(sent()[1]).toMatchObject({ kind: 'Payment', amount: '1000', advanceTo: 'Agent', advancePartyId: 'agent-a' })
    expect(sent()[1]).not.toHaveProperty('counterparty')
  })

  it("doesn't offer an advance to an agent to someone who doesn't approve payouts", async () => {
    const finance = { ...admin, permissions: admin.permissions!.filter((p) => p !== 'payouts.approve') }
    mockApi({ signedIn: finance, routes: routes([]) })
    await renderApp('/treasury')
    const add = await screen.findByRole('button', { name: 'سجّل حركة' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('نوع الحركة'), { target: { value: 'Payment' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'سلفة' })))
    const kinds = dialog.querySelector<HTMLSelectElement>('[name="advanceTo"]')!
    expect([...kinds.options].map((o) => o.value)).toEqual(['Partner', 'Student', 'Employee', 'Other'])
    expect(kinds.value).toBe('Partner')
  })

  it('says under each field of a location what is wrong, from the form or from the API', async () => {
    const calls: Call[] = []
    const answers = [
      json({ status: 400, errors: { name: ['Another location has this name.'] } }, 400),
      json({ status: 409, code: 'period_closed' }, 409),
    ]
    mockApi({ signedIn: admin, routes: routes(calls, (url) => (url.endsWith('/treasury/locations') ? answers.shift() : undefined)) })
    await renderApp('/treasury')
    await screen.findByRole('region', { name: 'السيولة' }, slow)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'ضيف مكان' })))
    const dialog = screen.getByRole('dialog')
    const save = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const name = within(dialog).getByLabelText('الاسم')
    const holder = within(dialog).getByLabelText('المسؤول')
    const opening = within(dialog).getByLabelText('الرصيد الافتتاحي')
    const openedOn = within(dialog).getByLabelText('تاريخ الافتتاح')
    await act(async () => fireEvent.change(opening, { target: { value: '1,500' } }))
    await save()
    expect(name).toHaveAccessibleDescription('هالحقل لازم.')
    expect(holder).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(opening).toHaveAccessibleDescription(/^اكتب صفر أو أكتر/)
    expect(calls.some((c) => c.method === 'POST')).toBe(false)

    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'سارة' })).toBeInTheDocument())
    await act(async () => fireEvent.change(name, { target: { value: 'الخزنة الرئيسية' } }))
    await act(async () => fireEvent.change(holder, { target: { value: '2' } }))
    await act(async () => fireEvent.change(opening, { target: { value: '0' } }))
    await save()
    await waitFor(() => expect(name).toHaveAccessibleDescription('في مكان تاني بنفس الاسم.'))
    await save()
    await waitFor(() => expect(openedOn).toHaveAccessibleDescription(/هالفترة مسكّرة/))
    expect(name).toBeValid()
  })

  it('lets whoever holds a custody confirm what arrives and count it', async () => {
    const calls: Call[] = []
    const holder: CurrentUser = { ...staff, position: 'SalesConsultant', permissions: ['leads.manage'], holdsCash: true }
    mockApi({ signedIn: holder, routes: routes(calls) })
    await renderApp('/treasury/mine')
    expect(await screen.findByRole('link', { name: 'عهدتي' }, slow)).toHaveAttribute('href', '/treasury/mine')
    expect(screen.queryByRole('link', { name: 'الخزنة' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(await screen.findByRole('button', { name: 'وصلت' }, slow)))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/movements/m1/confirm'))).toBe(true))

    await act(async () => fireEvent.click(screen.getByRole('link', { name: 'عهدة سارة' })))
    await screen.findByRole('heading', { name: 'عهدة سارة' }, slow)
    await act(async () => fireEvent.change(await screen.findByLabelText('المعدود بالـ USD', {}, slow), { target: { value: '9950' } }))
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'سجّل الجرد' })))
    expect(await screen.findByRole('status')).toHaveTextContent('في فرق \u200e-$50')
    expect(calls.find((c) => c.url.endsWith('/counts'))?.body).toEqual({ counted: 9950 })
    // Only finance enters company movements; the holder puts in their own money for approval.
    expect(screen.queryByRole('button', { name: 'سجّل حركة' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'حطيت من مالي بالعهدة' })).toBeInTheDocument()
  })
})
