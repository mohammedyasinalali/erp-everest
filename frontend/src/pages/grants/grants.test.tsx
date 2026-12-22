import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import { emptySale, saleBody } from '../../grants/sale'
import type { GrantDetail, GrantRow, GrantsView } from '../../grants/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const grant = (over: Partial<GrantRow>): GrantRow => ({
  id: 'g1',
  number: 7,
  source: 'Target',
  status: 'InStock',
  universityId: 'u1',
  university: 'Medipol',
  partnerId: null,
  partner: null,
  currency: 'USD',
  nominalValue: 4000,
  cashCost: 0,
  valuation: 1600,
  marketPrice: null,
  marketPriceOn: null,
  expectedDifference: null,
  lossFloor: null,
  receivedOn: '2026-11-01',
  validUntil: '2026-12-01',
  ageDays: 15,
  expiresSoon: true,
  expired: false,
  faculties: 'Engineering',
  language: 'English',
  replacesNumber: null,
  replacedByNumber: null,
  sale: null,
  ...over,
})

const list: GrantsView = {
  rows: [grant({}), grant({ id: 'g2', number: 8, valuation: null, expiresSoon: false, validUntil: null })],
  stock: [{ currency: 'USD', count: 2, capital: 1600, nominal: 8000, market: null, expectedDifference: 0 }],
}

const detail = (g: GrantRow): GrantDetail => ({
  grant: g,
  agreementId: null,
  sourceReference: null,
  exceptions: null,
  note: null,
  valuedBy: 'علي',
  valuedAt: '2026-11-02T08:00:00Z',
  lossApprovedBy: null,
  lossNote: null,
  swapDifference: null,
  replacesId: null,
  replacedById: null,
  withdrawnFor: null,
  withdrawnOn: null,
  commissionCollectionId: null,
  sales: [],
})

function body(init?: RequestInit) {
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function routes(calls: Call[], sell?: () => Response): Route[] {
  return [
    (url, method, init) => {
      if (url.includes('/api/agents')) return json([{ id: 'a1', fullName: 'وكيل الشمال', city: 'Halab', country: 'Syria', phone: '+963' }])
      if (!url.includes('/api/grants')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/offsets')) return json([{ id: 'o1', openedOn: '2026-11-10', balance: 2000, currency: 'USD', reason: 'حصة الوكيل' }])
      if (url.includes('/receipts')) return json([])
      if (url.endsWith('/sell')) return sell?.() ?? json(detail(grant({ status: 'Sold' })))
      if (url.endsWith('/loss-approval')) return json(detail(grant({ lossFloor: 1500 })))
      if (url.endsWith('/api/grants/g1')) return json(detail(grant({})))
      if (url.endsWith('/api/grants') || url.includes('/api/grants?')) return json(list)
      return undefined
    },
  ]
}

const finance: CurrentUser = { ...staff, position: 'FinanceOfficer', permissions: ['grants.view', 'grants.manage'] }
const seller: CurrentUser = { ...staff, position: 'SalesManager', permissions: ['grants.view', 'grants.sell'] }

describe('Grants', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists the stock with its capital and what has no capital yet', async () => {
    mockApi({ signedIn: finance, routes: routes([]) })
    await renderApp('/grants')
    const table = await screen.findByRole('region', { name: 'المنح' }, slow)
    const first = within(table).getByText('G-7').closest('tr')!
    expect(first).toHaveTextContent('Medipol')
    expect(first).toHaveTextContent('$1,600')
    expect(first).toHaveTextContent('قربت تنتهي')
    expect(within(table).getByText('G-8').closest('tr')!).toHaveTextContent('بلا رأس مال')
    expect(screen.getByText('المخزون غير المباع USD · 2')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'أضف منحة' })).toBeInTheDocument()
  })

  it('a seller sells against the agent balance and is told when it needs approval first', async () => {
    const calls: Call[] = []
    const refuse = () => json({ title: 'loss', status: 409, code: 'loss_approval_required', valuation: 1600, price: 1500 }, 409)
    mockApi({ signedIn: seller, routes: routes(calls, refuse) })
    await renderApp('/grants/g1')
    // A seller can't set the capital.
    await screen.findByText('$1,600', {}, slow)
    expect(screen.queryByRole('button', { name: 'حدد رأس المال' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'بيع' })))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('الدفع'), { target: { value: 'Offset' } }))
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'وكيل الشمال' })).toBeInTheDocument())
    await act(async () => fireEvent.change(within(dialog).getByLabelText('وكيل'), { target: { value: 'a1' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('سعر البيع'), { target: { value: '1500' } }))
    await waitFor(() => expect(within(dialog).getByRole('option', { name: /حصة الوكيل/ })).toBeInTheDocument())
    await act(async () => fireEvent.change(within(dialog).getByLabelText('اللي الشركة مديونة فيه للوكيل'), { target: { value: 'o1' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'بيع' })))

    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/sell'))?.body).toMatchObject({
        kind: 'Offset',
        buyer: 'Agent',
        buyerId: 'a1',
        price: 1500,
        offsetObligationId: 'o1',
        movementId: null,
      }),
    )
    await waitFor(() =>
      expect(within(dialog).getByRole('textbox', { name: 'سعر البيع' })).toHaveAccessibleDescription(/بدو موافقة المدير التنفيذي أو النائب أول/),
    )
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: سعر البيع.')
  })

  it('says under each field of a sale what is wrong, before sending and when the API refuses', async () => {
    const calls: Call[] = []
    const refuse = () => json({ status: 400, errors: { application: ['No application'], sale: ['Not in stock'] } }, 400)
    mockApi({ signedIn: seller, routes: routes(calls, refuse) })
    await renderApp('/grants/g1')
    await screen.findByText('$1,600', {}, slow)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'بيع' })))
    const dialog = screen.getByRole('dialog')
    const box = (name: string) => within(dialog).getByRole('textbox', { name })
    const costs = box('تكاليف مباشرة')
    await act(async () => fireEvent.change(costs, { target: { value: '1,5' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'بيع' })))
    expect(within(dialog).getByRole('combobox', { name: 'وكيل' })).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(box('سعر البيع')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(costs).toHaveAccessibleDescription(/أكبر من صفر/)
    expect(within(dialog).getByRole('combobox', { name: 'المقبوض اللي دفعها' })).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(calls.some((c) => c.url.endsWith('/sell'))).toBe(false)

    await act(async () => fireEvent.change(within(dialog).getByRole('combobox', { name: 'المشتري' }), { target: { value: 'Agent' } }))
    await act(async () => fireEvent.change(within(dialog).getByRole('combobox', { name: 'الدفع' }), { target: { value: 'Deferred' } }))
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'وكيل الشمال' })).toBeInTheDocument())
    await act(async () => fireEvent.change(within(dialog).getByRole('combobox', { name: 'وكيل' }), { target: { value: 'a1' } }))
    await act(async () => fireEvent.change(box('سعر البيع'), { target: { value: '1900' } }))
    await act(async () => fireEvent.change(costs, { target: { value: '' } }))
    await act(async () => fireEvent.change(box('المستند'), { target: { value: 'تعهد 14' } }))
    await act(async () => fireEvent.change(box('رمز طلب الطالب (إذا معروف)'), { target: { value: 'EVER-9' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'بيع' })))
    await waitFor(() => expect(box('رمز طلب الطالب (إذا معروف)')).toHaveAccessibleDescription('ما في طلب بهالرمز بجامعة المنحة.'))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('المنحة ما بتنباع')
  })

  it('the CEO approves a sale under capital in writing', async () => {
    const calls: Call[] = []
    const ceo: CurrentUser = { ...admin }
    mockApi({ signedIn: ceo, routes: routes(calls) })
    await renderApp('/grants/g1')
    await screen.findByText('$1,600', {}, slow)
    await act(async () => fireEvent.click(await screen.findByRole('button', { name: 'وافق على بيع تحت رأس المال' }, slow)))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('موافق لحد'), { target: { value: '1500' } }))
    // The written approval is required.
    expect(within(dialog).getByLabelText('نص الموافقة الخطية')).toBeRequired()
    await act(async () => fireEvent.change(within(dialog).getByLabelText('نص الموافقة الخطية'), { target: { value: 'موافقة علي' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/loss-approval'))?.body).toEqual({ floor: 1500, note: 'موافقة علي' }))
  })
})

describe('A sale before it is sent', () => {
  it('needs a receipt to be paid now: no reservation without payment', () => {
    const draft = { ...emptySale, buyer: 'Other' as const, buyerName: 'أهل الطالب', price: '1900' }
    expect(saleBody(draft)).toBeNull()
    expect(saleBody({ ...draft, movementId: 'm1' })).toMatchObject({ kind: 'Paid', buyerId: null, buyerName: 'أهل الطالب', movementId: 'm1' })
  })

  it('sells on credit or by offset only to an agent, and credit needs its document', () => {
    const agent = { ...emptySale, agentId: 'a1', price: '1300', kind: 'Deferred' as const }
    expect(saleBody(agent)).toBeNull()
    expect(saleBody({ ...agent, documentRef: 'تعهد 14' })).toMatchObject({ kind: 'Deferred', documentRef: 'تعهد 14', movementId: null })
    expect(saleBody({ ...agent, buyer: 'Student', application: 'EVER-1', documentRef: 'x' })).toBeNull()
  })
})
