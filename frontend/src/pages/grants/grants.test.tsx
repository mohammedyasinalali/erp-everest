import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import { emptySale, saleBody } from '../../grants/sale'
import type { GrantDetail, GrantRow, GrantSaleRow, GrantsView } from '../../grants/types'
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
  agreement: null,
  allowedAttempts: null,
  attemptsUsed: 0,
  attempts: [],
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
  legacyRef: null,
})

function body(init?: RequestInit) {
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

const sale: GrantSaleRow = {
  id: 's1', grantId: 'g1', kind: 'Deferred', buyer: 'Agent', buyerId: 'a1', buyerName: 'وكيل الشمال', seller: 'سارة', price: 1900, capital: 1600,
  directCosts: 0, result: 300, currency: 'USD', soldOn: '2026-11-20', documentRef: 'تعهد 3', applicationCode: null, student: null, issuance: 'NotIssued',
  deliveredOn: null, lossApproved: false, status: 'Active', cancelledFor: null, cancelledOn: null, cancelReason: null, refund: null, obligationId: null, owed: null,
  received: 0, kept: null,
}

function routes(calls: Call[], sell?: () => Response, one: GrantDetail = detail(grant({}))): Route[] {
  return [
    (url, method, init) => {
      if (url.includes('/api/agents')) return json([{ id: 'a1', fullName: 'وكيل الشمال', city: 'Halab', country: 'Syria', phone: '+963' }])
      if (!url.includes('/api/grants')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/offsets')) return json([{ id: 'o1', openedOn: '2026-11-10', balance: 2000, currency: 'USD', reason: 'حصة الوكيل' }])
      if (url.includes('/receipts')) return json([])
      if (url.endsWith('/sell')) return sell?.() ?? json(detail(grant({ status: 'Sold' })))
      if (url.endsWith('/loss-approval')) return json(detail(grant({ lossFloor: 1500 })))
      if (url.endsWith('/cancel')) return json(one)
      if (url.includes('/origins')) {
        const covers = url.includes('universityId=u1')
        return json([
          { id: 'p1', name: 'شركة النور', agreements: covers ? [{ id: 'v2', version: 2, effectiveFrom: '2026-09-01', endsOn: null }] : [] },
          { id: 'p2', name: 'شركة الأمل', agreements: [] },
        ])
      }
      if (url.endsWith('/api/grants/g1') || url.includes('/g1/') || url.includes('/attempts/')) return json(one)
      if (url.endsWith('/api/grants') && method === 'POST') return json(one, 201)
      if (url.endsWith('/api/grants') || url.includes('/api/grants?')) return json(list)
      return undefined
    },
  ]
}

const universities: Route = (url) =>
  url.endsWith('/api/universities') ? json([{ id: 'u1', name: 'Medipol', country: 'Turkey', city: null, students: 0 }]) : undefined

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

  it('a new grant names the agreement it came under, among those that cover its university', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: finance, routes: [universities, ...routes(calls)] })
    await renderApp('/grants')
    const add = await screen.findByRole('button', { name: 'أضف منحة' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog')
    const change = (label: string, value: string) => act(async () => fireEvent.change(within(dialog).getByLabelText(label), { target: { value } }))
    await within(dialog).findByRole('option', { name: 'Medipol' }, slow)
    await within(dialog).findByRole('option', { name: 'شركة النور' }, slow)
    expect(within(dialog).queryByLabelText('الاتفاقية')).not.toBeInTheDocument()
    await change('الجهة', 'p1')
    await change('الجامعة', 'u1')
    await within(dialog).findByRole('option', { name: /الإصدار 2/ }, slow)
    await change('الاتفاقية', 'v2')
    await change('القيمة الاسمية', '4000')
    const allowed = within(dialog).getByLabelText(/عدد المحاولات/)
    await act(async () => fireEvent.change(allowed, { target: { value: '0' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(allowed).toHaveAccessibleDescription(/من 1 لـ 100/)
    await act(async () => fireEvent.change(allowed, { target: { value: '3' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'POST')?.body).toMatchObject({ source: 'Target', universityId: 'u1', partnerId: 'p1', agreementId: 'v2', allowedAttempts: 3 }),
    )
  })

  it('asks a grant from before the books opened for its old reference, and says when that one already came in', async () => {
    const posts: unknown[] = []
    const stock: Route = (url, method, init) => {
      if (url.endsWith('/api/grants') && method === 'POST') {
        posts.push(body(init))
        return posts.length === 1 ? json({ title: 'Already brought in', status: 409, code: 'legacy_ref_used' }, 409) : json(detail(grant({})), 201)
      }
      return url.endsWith('/api/grants') || url.includes('/api/grants?') ? json({ ...list, booksOpenedOn: '2026-11-16' }) : undefined
    }
    mockApi({ signedIn: finance, routes: [universities, stock, ...routes([], undefined, { ...detail(grant({})), legacyRef: 'OLD-18' })] })
    await renderApp('/grants')
    await screen.findByRole('link', { name: 'G-7' }, slow)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'أضف منحة' })))
    const dialog = screen.getByRole('dialog')
    const change = (label: string, value: string) => act(async () => fireEvent.change(within(dialog).getByLabelText(label), { target: { value } }))
    const save = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await within(dialog).findByRole('option', { name: 'Medipol' }, slow)
    await change('الجامعة', 'u1')
    await change('القيمة الاسمية', '4000')

    // Received since the books opened, it may carry a reference and needs none.
    const reference = within(dialog).getByLabelText('المرجع بالسجلات القديمة')
    expect(reference).not.toBeRequired()
    expect(within(dialog).queryByText(/المخزون الافتتاحي/)).not.toBeInTheDocument()

    // From before that day it is opening stock: the form says so and doesn't send it without its reference.
    await change('تاريخ الاستلام', '2026-10-01')
    expect(reference).toBeRequired()
    expect(within(dialog).getByText(/استُلمت قبل فتح الدفاتر/)).toHaveTextContent('16')
    await save()
    expect(reference).toHaveAccessibleDescription('هالحقل لازم.')
    expect(posts).toHaveLength(0)

    // The same reference a second time is refused under its field, in words.
    await act(async () => fireEvent.change(reference, { target: { value: ' OLD-17 ' } }))
    await save()
    await waitFor(() => expect(reference).toHaveAccessibleDescription('في منحة بهالمرجع انفاتت قبل.'), slow)
    expect(posts[0]).toMatchObject({ source: 'Target', receivedOn: '2026-10-01', legacyRef: 'OLD-17' })

    await act(async () => fireEvent.change(reference, { target: { value: 'OLD-18' } }))
    await save()
    // The grant's page shows the reference it came in with.
    expect(await screen.findByText('OLD-18', undefined, slow)).toBeInTheDocument()
    expect(screen.getByText('المرجع بالسجلات القديمة')).toBeInTheDocument()
    expect(posts[1]).toMatchObject({ legacyRef: 'OLD-18' })
  })

  it('every grant entered while the books have not opened is opening stock', async () => {
    const unopened: Route = (url, method) =>
      method === 'GET' && (url.endsWith('/api/grants') || url.includes('/api/grants?')) ? json({ ...list, booksOpenedOn: null }) : undefined
    mockApi({ signedIn: finance, routes: [universities, unopened, ...routes([])] })
    await renderApp('/grants')
    await screen.findByRole('link', { name: 'G-7' }, slow)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'أضف منحة' })))
    const dialog = screen.getByRole('dialog')
    expect(within(dialog).getByLabelText('المرجع بالسجلات القديمة')).toBeRequired()
    expect(within(dialog).getByText(/الدفاتر لسا ما انفتحت/)).toBeInTheDocument()
  })

  it('finance corrects the terms, and tracks attempts only on a sold grant', async () => {
    const calls: Call[] = []
    const sold: GrantDetail = {
      ...detail(grant({ status: 'Sold', partnerId: 'p1', partner: 'شركة النور', sale, validUntil: '2027-08-01' })),
      agreement: { id: 'v2', version: 2, effectiveFrom: '2026-09-01', endsOn: null },
      allowedAttempts: 2,
      attemptsUsed: 1,
      attempts: [{ id: 't1', on: '2026-11-25', applicationCode: 'EVER-7', student: 'رنا', outcome: 'Refused', answeredOn: '2026-11-28', note: 'العدد كامل', recordedBy: 'سارة' }],
    }
    mockApi({ signedIn: finance, routes: [universities, ...routes(calls, undefined, sold)] })
    const { unmount } = await renderApp('/grants/g1')
    const card = await screen.findByRole('region', { name: 'محاولات الاستخدام' }, slow)
    expect(card).toHaveTextContent('انعمل 1 من 2')
    expect(card).toHaveTextContent('العدد كامل')

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'عدّل الشروط' })))
    let dialog = screen.getByRole('dialog')
    await within(dialog).findByRole('option', { name: /الإصدار 2/ }, slow)
    await act(async () => fireEvent.change(within(dialog).getByLabelText('الاستثناءات'), { target: { value: 'الطب' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/terms'))?.body).toEqual({
        partnerId: 'p1', agreementId: 'v2', allowedAttempts: 2, faculties: 'Engineering', exceptions: 'الطب', language: 'English',
        validUntil: '2027-08-01', sourceReference: null, note: null,
      }),
    )
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'سجّل محاولة' })))
    dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('رمز طلب الطالب'), { target: { value: 'EVER-8' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/attempts'))?.body).toEqual({ application: 'EVER-8', on: '2026-12-10', note: null }))
    unmount()
    vi.unstubAllGlobals()

    // Nothing left to try, and a seller changes none of it.
    const used: GrantDetail = { ...sold, attemptsUsed: 2 }
    mockApi({ signedIn: { ...finance, permissions: ['grants.view', 'grants.manage', 'grants.sell'] }, routes: routes([], undefined, used) })
    const again = await renderApp('/grants/g1')
    expect(await screen.findByText(/خلصت المحاولات/, {}, slow)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'سجّل محاولة' })).not.toBeInTheDocument()
    again.unmount()
    vi.unstubAllGlobals()

    mockApi({ signedIn: seller, routes: routes([], undefined, sold) })
    await renderApp('/grants/g1')
    await screen.findByRole('region', { name: 'محاولات الاستخدام' }, slow)
    expect(screen.queryByRole('button', { name: 'عدّل الشروط' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'سجّل محاولة' })).not.toBeInTheDocument()
  })

  it('a waiting attempt gets its answer, with the reason when it is refused', async () => {
    const calls: Call[] = []
    const waiting: GrantDetail = {
      ...detail(grant({ status: 'Sold', sale, validUntil: null })),
      attemptsUsed: 1,
      attempts: [{ id: 't1', on: '2026-11-25', applicationCode: 'EVER-7', student: 'رنا', outcome: 'Waiting', answeredOn: null, note: null, recordedBy: 'سارة' }],
    }
    mockApi({ signedIn: finance, routes: routes(calls, undefined, waiting) })
    await renderApp('/grants/g1')
    const record = await screen.findByRole('button', { name: 'سجّل الجواب' }, slow)
    expect(screen.queryByRole('button', { name: 'سجّل محاولة' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(record))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'انرفضت' })))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('textbox', { name: 'سبب الرفض' })).toBeInvalid()
    await act(async () => fireEvent.change(within(dialog).getByRole('textbox', { name: 'سبب الرفض' }), { target: { value: 'العدد كامل' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/t1/answer'))?.body).toEqual({ accepted: false, on: '2026-12-10', note: 'العدد كامل' }))
  })

  it('cancelling a sale says what goes back of what it brought in, and asks nothing when nothing came in', async () => {
    const calls: Call[] = []
    const part: GrantSaleRow = { ...sale, owed: 1400, received: 500 }
    const sold: GrantDetail = { ...detail(grant({ status: 'Sold', validUntil: null, sale: part })), sales: [part] }
    mockApi({ signedIn: finance, routes: routes(calls, undefined, sold) })
    const { unmount } = await renderApp('/grants/g1')
    const open = await screen.findByRole('button', { name: 'ألغِ البيع' }, slow)
    await act(async () => fireEvent.click(open))
    let dialog = screen.getByRole('dialog')
    const save = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const note = () => act(async () => fireEvent.change(within(dialog).getByRole('textbox', { name: 'ملاحظة' }), { target: { value: 'انسحب الطالب' } }))
    const back = within(dialog).getByRole('textbox', { name: /قديش بيرجع للمشتري/ })
    const type = (value: string) => act(async () => fireEvent.change(back, { target: { value } }))
    expect(dialog).toHaveTextContent(/المقبوض عن هالبيع: .?\$500/)

    // Something came in: silence isn't an answer, and no more than came in goes back.
    await note()
    await save()
    expect(back).toHaveAccessibleDescription('هالحقل لازم.')
    await type('600')
    await save()
    expect(back).toHaveAccessibleDescription(/من 0 لحد كامل المقبوض/)
    expect(calls.some((c) => c.url.endsWith('/cancel'))).toBe(false)

    // Zero says the company keeps it all.
    await type('0')
    expect(dialog).toHaveTextContent(/بيبقى للشركة .?\$500/)
    await type('200')
    expect(dialog).toHaveTextContent(/بيبقى للشركة .?\$300/)
    await save()
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/sales/s1/cancel'))?.body).toEqual({ reason: 'NotAdmitted', refund: 200, note: 'انسحب الطالب', on: null }),
    )
    unmount()
    vi.unstubAllGlobals()

    // Set against the agent's balance, the sale brought in no cash: nothing is asked. An earlier cancelled sale shows what
    // went back and what stayed.
    const offset: GrantSaleRow = { ...sale, id: 's2', kind: 'Offset' }
    const gone: GrantSaleRow = { ...part, status: 'Cancelled', cancelledFor: 'StudentWithdrew', cancelledOn: '2026-11-25', cancelReason: 'انسحب', owed: 0, refund: 200, kept: 300 }
    const again: Call[] = []
    mockApi({ signedIn: finance, routes: routes(again, undefined, { ...detail(grant({ status: 'Sold', validUntil: null, sale: offset })), sales: [offset, gone] }) })
    await renderApp('/grants/g1')
    const cancel = await screen.findByRole('button', { name: 'ألغِ البيع' }, slow)
    const row = screen.getByText('الطالب تراجع').closest('tr')!
    expect(row).toHaveTextContent('مردود: $200')
    expect(row).toHaveTextContent('بقي للشركة: $300')
    await act(async () => fireEvent.click(cancel))
    dialog = screen.getByRole('dialog')
    expect(within(dialog).queryByRole('textbox', { name: /قديش بيرجع للمشتري/ })).not.toBeInTheDocument()
    expect(dialog).toHaveTextContent('ما انقبض شي عن هالبيع')
    await note()
    await save()
    await waitFor(() =>
      expect(again.find((c) => c.url.endsWith('/sales/s2/cancel'))?.body).toEqual({ reason: 'NotAdmitted', refund: null, note: 'انسحب الطالب', on: null }),
    )
  })

  it('the results show what was kept of cancelled sales, inside the net', async () => {
    const line = { key: 'total', currency: 'USD', sales: 1, revenue: 1900, capital: 1600, directCosts: 0, result: 300, withdrawn: 0, withdrawnLoss: 0, cancelled: 1, kept: 400, net: 700 }
    const results: Route = (url) =>
      url.includes('/api/grants/results')
        ? json({ from: '2026-01-01', to: '2026-12-10', bySource: [], byUniversity: [], byMonth: [], total: [line], stock: [], ages: [], expiringSoon: [] })
        : undefined
    mockApi({ signedIn: finance, routes: [results] })
    await renderApp('/grants/results')
    const row = (await screen.findByText('كل المنح', {}, slow)).closest('tr')!
    expect(screen.getByRole('columnheader', { name: 'بقي من بيوع ملغاة' })).toBeInTheDocument()
    expect(row).toHaveTextContent('$400 ×1')
    expect(row).toHaveTextContent('$700')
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
