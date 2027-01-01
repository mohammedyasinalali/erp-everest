import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { ObligationRow, ObligationsView, ObligationView } from '../../treasury/types'
import { admin, json, mockApi, renderApp, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const row = (over: Partial<ObligationRow>): ObligationRow => ({
  id: 'adv',
  kind: 'Advance',
  direction: 'OwedToUs',
  partyKind: 'Agent',
  partyId: 'agent-a',
  partyName: 'وكيل أ',
  amount: 20000,
  currency: 'USD',
  settled: 4500,
  balance: 15500,
  status: 'Open',
  openedOn: '2026-11-01',
  dueOn: null,
  daysOverdue: null,
  reason: 'سلفة على عمولات الموسم',
  legacyRef: null,
  originMovementId: 'pay',
  originKind: 'Payment',
  createdBy: 'محمد',
  cancelReason: null,
  ...over,
})

const advance = row({})
const sameAgent = row({ id: 'owed-a', kind: 'Debt', direction: 'OwedByUs', amount: 3000, settled: 0, balance: 3000, reason: 'عمولة', originMovementId: null, originKind: null })
const otherParty = row({ id: 'owed-p', kind: 'Debt', direction: 'OwedByUs', partyKind: 'Partner', partyId: 'partner-b', partyName: 'جهة ب', amount: 15000, settled: 0, balance: 15000, originMovementId: null, originKind: null })

const view: ObligationView = {
  obligation: advance,
  allocations: [
    { id: 'a1', kind: 'Offset', movementId: null, movementKind: null, movementLocation: null, otherId: 'old', otherParty: 'وكيل أ', amount: 1500,
      currency: 'USD', on: '2026-11-10', by: 'سارة', at: '', note: null, authorizationFileId: null, reversedAt: null, reverseReason: null },
  ],
  cashSources: [],
  counterparts: [sameAgent, otherParty],
  today: '2026-11-16',
  closedThrough: null,
}

function body(init?: RequestInit) {
  if (init?.body instanceof FormData) return Object.fromEntries([...init.body.entries()].map(([k, v]) => [k, typeof v === 'string' ? v : 'file']))
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function routes(calls: Call[]): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/treasury')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/api/treasury/obligations/adv')) return json(view)
      if (url.includes('/api/treasury/obligations/owed-a')) {
        return json({ ...view, obligation: { ...sameAgent, isCommission: true }, allocations: [], counterparts: [advance], canOpenAgent: true } satisfies ObligationView)
      }
      if (url.includes('/api/treasury/obligations/salary')) {
        const salary = { ...sameAgent, id: 'salary', partyKind: 'Employee' as const, partyName: 'موظف', reason: 'Payroll 2026-10', isPayroll: true, payslipId: 'p1' }
        return json({ ...view, obligation: salary, allocations: [], counterparts: [] } satisfies ObligationView)
      }
      if (url.includes('/api/treasury/obligations')) {
        return json({
          totals: [{ direction: 'OwedToUs', kind: 'Advance', currency: 'USD', balance: 15500, count: 1, overdue: 0 }],
          items: [advance, row({ id: 'late', kind: 'Debt', partyName: 'طالب متأخر', partyKind: 'Student', dueOn: '2026-11-01', daysOverdue: 15, originKind: null })],
        } satisfies ObligationsView)
      }
      if (url.endsWith('/api/treasury/allocations')) return json({ ...view.allocations[0], id: 'new' }, 201)
      if (url.endsWith('/api/treasury')) return json({ today: '2026-11-16', booksOpenedOn: '2026-11-16' })
      return undefined
    },
  ]
}

describe('Debts and advances', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists what is open with what is late', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/treasury/obligations')
    // A box per direction, kind and currency.
    expect((await screen.findAllByText('إلنا · سلفة', {}, slow)).length).toBeGreaterThan(0)
    expect(screen.getAllByText('$15,500').length).toBeGreaterThan(0)
    expect(screen.getByRole('link', { name: 'وكيل أ' })).toHaveAttribute('href', '/treasury/obligations/adv')
    expect(screen.getByText('متأخرة 15 يوم')).toBeInTheDocument()
  })

  it("sends an agent's commission to the agent's page to be paid", async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/treasury/obligations/owed-a')
    expect(await screen.findByRole('link', { name: 'افتح صفحة الوكيل' }, slow)).toHaveAttribute('href', '/agents/agent-a')
    expect(screen.getByRole('button', { name: 'خصّص' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'ألغِ الذمة' })).not.toBeInTheDocument()
  })

  it("says an agent's commissions are the CEO's to set against an advance when they aren't offered", async () => {
    mockApi({
      signedIn: admin,
      routes: [
        (url) =>
          url.includes('/api/treasury/obligations/adv')
            ? json({ ...view, counterparts: [otherParty], commissionsWithheld: true } satisfies ObligationView)
            : undefined,
        ...routes([]),
      ],
    })
    await renderApp('/treasury/obligations/adv')
    expect(await screen.findByText(/عمولات الوكيل ما بتنعرض هون للمقاصة/, {}, slow)).toBeInTheDocument()
  })

  it('asks for the cost centre unless the debt is from before the books opened', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/treasury/obligations')
    const add = await screen.findByRole('button', { name: 'ضيف ذمة أو سلفة' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog')
    const field = <T extends HTMLElement>(name: string) => dialog.querySelector<T>(`[name="${name}"]`)!
    await act(async () => fireEvent.change(field('direction'), { target: { value: 'OwedByUs' } }))
    expect(field<HTMLSelectElement>('costCentreId').required).toBe(true)
    // Text in the old reference doesn't make this month's bill an old balance.
    await act(async () => fireEvent.change(field('legacyRef'), { target: { value: 'OLD-1' } }))
    expect(field<HTMLSelectElement>('costCentreId').required).toBe(true)
    expect(within(dialog).getByText(/قبل فتح الدفاتر/)).toBeInTheDocument()
    await act(async () => fireEvent.change(field('openedOn'), { target: { value: '2026-11-15' } }))
    expect(field<HTMLSelectElement>('costCentreId').required).toBe(false)
  })

  it("offers an agent to owe the company only to whoever approves payouts", async () => {
    const finance = { ...admin, permissions: admin.permissions!.filter((p) => p !== 'payouts.approve') }
    mockApi({ signedIn: finance, routes: routes([]) })
    await renderApp('/treasury/obligations')
    const add = await screen.findByRole('button', { name: 'ضيف ذمة أو سلفة' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog')
    const field = (name: string) => dialog.querySelector<HTMLSelectElement>(`[name="${name}"]`)!
    const offered = () => [...field('partyKind').options].map((o) => o.value)
    // Owed to the company: no agent, and the first of the others is chosen.
    expect(field('direction').value).toBe('OwedToUs')
    expect(offered()).toEqual(['Partner', 'Student', 'Employee', 'Other'])
    expect(field('partyKind').value).toBe('Partner')
    // What the company owes an agent is finance's as before; turning it round drops the agent again.
    await act(async () => fireEvent.change(field('direction'), { target: { value: 'OwedByUs' } }))
    expect(offered()).toContain('Agent')
    await act(async () => fireEvent.change(field('partyKind'), { target: { value: 'Agent' } }))
    await act(async () => fireEvent.change(field('direction'), { target: { value: 'OwedToUs' } }))
    expect(offered()).not.toContain('Agent')
    expect(field('partyKind').value).toBe('Partner')
  })

  it("leaves what a payslip owes to payroll: no cancelling it here", async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/treasury/obligations/salary')
    expect(await screen.findByRole('link', { name: 'افتح كشف الراتب' }, slow)).toHaveAttribute('href', '/payroll/payslips/p1')
    expect(screen.queryByRole('button', { name: 'ألغِ الذمة' })).not.toBeInTheDocument()
  })

  it('offsets an advance against the same agent and needs the authorization for another party', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/treasury/obligations/adv')
    expect(await screen.findByRole('heading', { name: 'وكيل أ' }, slow)).toBeInTheDocument()
    expect(screen.getByText('انفتحت من صرف، فما بتندفع مرة تانية.')).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'خصّص' })))
    const dialog = screen.getByRole('dialog')
    // The same agent comes first: an offset.
    expect(within(dialog).getByText(/مقاصة مع نفس الطرف/)).toBeInTheDocument()
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ بالـ USD'), { target: { value: '3500' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'خصّص' })))
    // Never more than what's left on the other side.
    const amount = within(dialog).getByRole('textbox', { name: 'المبلغ بالـ USD' })
    expect(amount).toHaveAccessibleDescription('ما بيضل غير $3,000 للتخصيص.')
    await act(async () => fireEvent.change(amount, { target: { value: '2000' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'خصّص' })))
    await waitFor(() => expect(calls.find((c) => c.method === 'POST')?.body).toMatchObject({ targetId: 'adv', sourceId: 'owed-a', amount: '2000' }))

    // Another party: a settlement, which needs the signed authorization first.
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'خصّص' })))
    const again = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(again).getByLabelText('من وين'), { target: { value: 'o:owed-p' } }))
    expect(within(again).getByText(/لازم مستند التفويض الموقّع/)).toBeInTheDocument()
    await act(async () => fireEvent.change(within(again).getByLabelText('المبلغ بالـ USD'), { target: { value: '1000' } }))
    await act(async () => fireEvent.click(within(again).getByRole('button', { name: 'خصّص' })))
    expect(within(again).getByText('التسوية بين طرفين بدها مستند التفويض الموقّع.').closest('.field')).toHaveTextContent('مستند التفويض')
    expect(calls.filter((c) => c.method === 'POST')).toHaveLength(1)
  })
})
