import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CommissionDetail, CommissionsPage } from '../../commissions/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const base: CommissionDetail = {
  id: 'c1',
  applicationId: 'p1',
  applicationCode: 'EVER-000001',
  applicationStage: 'PaymentUnderReview',
  student: { id: 's1', name: 'عمر الشامي' },
  university: 'Bahçeşehir University',
  fee: { amount: 8000, currency: 'USD' },
  partnerId: 'pa1',
  partner: 'Bahçeşehir University',
  agreementId: 'v1',
  version: 1,
  status: 'Conditional',
  currency: 'USD',
  calculated: 2000,
  gross: 2000,
  tax: 0,
  bonus: 0,
  total: 2000,
  exceptionReason: null,
  enteredBy: null,
  enteredAt: null,
  expectedOn: null,
  required: ['PaymentProof', 'EnrollmentConfirmed'],
  met: ['PaymentProof'],
  confirmedAmount: null,
  confirmNote: null,
  confirmedBy: null,
  confirmedAt: null,
  invoiceNumber: null,
  invoicedOn: null,
  entitlement: 2000,
  collectedTotal: 0,
  collectedByKind: [],
  losses: 0,
  outstanding: 2000,
  reducedFrom: null,
  reducedOn: null,
  collections: [],
  claims: [],
  canReview: false,
  base: 'TuitionFee',
  needsReconfirmation: false,
}

const page: CommissionsPage = {
  items: [
    {
      id: 'c1',
      applicationId: 'p1',
      applicationCode: 'EVER-000001',
      student: { id: 's1', name: 'عمر الشامي' },
      university: 'Bahçeşehir University',
      partner: 'Bahçeşehir University',
      version: 1,
      status: 'Conditional',
      entitlement: { amount: 2000, currency: 'USD' },
      collected: { amount: 0, currency: 'USD' },
      outstanding: { amount: 2000, currency: 'USD' },
      expectedOn: '2027-03-01',
      reducedOn: null,
    },
  ],
  hasMore: false,
  totals: [
    { status: 'Conditional', currency: 'USD', count: 1, amount: 2000 },
    { status: 'Collected', currency: 'USD', count: 4, amount: 9000 },
  ],
}

function body(init?: RequestInit) {
  if (init?.body instanceof FormData) return Object.fromEntries(init.body.entries())
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

/** Answers every change with `next(current, call)`: the server's view after the change. */
function routes(calls: Call[], start: CommissionDetail, next: (c: CommissionDetail, call: Call) => CommissionDetail = (c) => c): Route[] {
  let current = start
  return [
    (url, method, init) => {
      if (!url.includes('/api/commissions')) return undefined
      const call = { url, method, body: body(init) }
      calls.push(call)
      if (url.includes('/api/commissions?')) return json(page)
      if (url.includes('/api/commissions/cash')) {
        return json({
          locations: [{ id: 'safe', name: 'الخزنة الرئيسية' }],
          receipts: [{ id: 'r1', operationOn: '2026-11-10', amount: 1000, free: 700, currency: 'USD', counterparty: 'بهتشه شهير', description: null }],
        })
      }
      if (method !== 'GET') current = next(current, call)
      return json(current)
    },
  ]
}

describe('Everest commissions', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists what is open with a summary by status and filters by status', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, base) })
    await renderApp('/commissions')
    const summary = await screen.findByRole('definition', {}, slow)
    expect(summary).toHaveTextContent('2,000')
    // Settled statuses aren't in the summary.
    expect(screen.queryByText('محصّلة', { selector: 'dt' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'EVER-000001' })).toHaveAttribute('href', '/commissions/c1')
    expect(calls[0].url).not.toContain('status=')

    await act(async () => fireEvent.change(screen.getByLabelText('الحالة'), { target: { value: 'UnderReview' } }))
    await waitFor(() => expect(calls.some((c) => c.url.includes('status=UnderReview'))).toBe(true))
  })

  it('finance ticks conditions and must give a reason for an amount other than the agreement', async () => {
    const calls: Call[] = []
    mockApi({
      signedIn: admin,
      routes: routes(calls, base, (c, call) =>
        call.url.endsWith('/conditions') ? { ...c, met: (call.body as { met: CommissionDetail['met'] }).met, status: 'Met' } : c,
      ),
    })
    await renderApp('/commissions/c1')
    const conditions = await screen.findByRole('region', { name: 'شروط الاستحقاق' }, slow)
    await act(async () => fireEvent.click(within(conditions).getByRole('checkbox', { name: 'التثبيت' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/conditions'))?.body).toEqual({ met: ['PaymentProof', 'EnrollmentConfirmed'] }))
    expect(await screen.findByText('كل الشروط تحققت. العمولة بانتظار مراجعة النائب.', {}, slow)).toBeInTheDocument()
    // Finance has no review button.
    expect(screen.queryByRole('button', { name: 'أكّد العمولة' })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'عدّل المبلغ' })))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('العمولة'), { target: { value: '2200' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('اكتب السبب')
    expect(calls.some((c) => c.method === 'PUT' && c.url.endsWith('/c1'))).toBe(false)

    await act(async () => fireEvent.change(within(dialog).getByLabelText('سبب الاختلاف عن الاتفاقية'), { target: { value: 'اتفاق خاص' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('الضريبة'), { target: { value: '200' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'PUT' && c.url.endsWith('/c1'))?.body).toEqual({
        gross: 2200,
        tax: 200,
        bonus: 0,
        expectedOn: null,
        reason: 'اتفاق خاص',
      }),
    )
  })

  it('the deputy confirms, then collections are recorded against what is outstanding', async () => {
    const calls: Call[] = []
    const met: CommissionDetail = { ...base, status: 'Met', met: ['PaymentProof', 'EnrollmentConfirmed'], canReview: true }
    mockApi({
      signedIn: admin,
      routes: routes(calls, met, (c, call) =>
        call.url.endsWith('/confirm')
          ? { ...c, status: 'Confirmed', confirmedAmount: 2000, confirmedBy: 'محمد', confirmedAt: '2026-12-15T10:00:00Z' }
          : { ...c, status: 'PartlyCollected', collectedTotal: 800, outstanding: 1200, collectedByKind: [{ kind: 'Cash', amount: 800 }] },
      ),
    })
    await renderApp('/commissions/c1')
    const target1 = await screen.findByRole('button', { name: 'أكّد العمولة' }, slow)
    await act(async () => fireEvent.click(target1))
    await act(async () => fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'أكّد العمولة' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/confirm'))?.body).toEqual({ amount: 2000, note: null }))

    const target2 = await screen.findByRole('button', { name: 'سجّل تحصيل' }, slow)
    await act(async () => fireEvent.click(target2))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ'), { target: { value: '2500' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('أكبر من الباقي')

    // Cash has to go somewhere, with its proof or why there's none.
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ'), { target: { value: '800' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('اختار لوين دخلت المصاري.')
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'الخزنة الرئيسية' })).toBeInTheDocument())
    await act(async () => fireEvent.change(within(dialog).getByLabelText('لوين دخلت المصاري'), { target: { value: 'l:safe' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('ارفع الإثبات أو اكتب ليش ما في.')
    expect(calls.some((c) => c.url.endsWith('/collections'))).toBe(false)

    await act(async () => fireEvent.change(within(dialog).getByLabelText('ليش ما في إثبات'), { target: { value: 'الإشعار لاحقاً' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/collections'))?.body).toMatchObject({
        kind: 'Cash', amount: '800', locationId: 'safe', exceptionReason: 'الإشعار لاحقاً',
      }),
    )
    const collection = await screen.findByRole('region', { name: 'الفوترة والتحصيل' }, slow)
    await waitFor(() => expect(within(collection).getByText('نقدي', { selector: 'dt' })).toBeInTheDocument())
  })

  it('uses a receipt already entered, and leaves grants out of the treasury', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, { ...base, status: 'Confirmed', confirmedAmount: 2000 }) })
    await renderApp('/commissions/c1')
    const open = async () => {
      const add = await screen.findByRole('button', { name: 'سجّل تحصيل' }, slow)
      await act(async () => fireEvent.click(add))
      return screen.getByRole('dialog')
    }
    let dialog = await open()
    await waitFor(() => expect(within(dialog).getByRole('option', { name: /بهتشه شهير · باقي \$700/ })).toBeInTheDocument())
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المبلغ'), { target: { value: '700' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('لوين دخلت المصاري'), { target: { value: 'm:r1' } }))
    // The receipt has its own day and proof.
    expect(within(dialog).queryByLabelText('التاريخ')).not.toBeInTheDocument()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/collections'))?.body).toEqual({ kind: 'Cash', amount: '700', movementId: 'r1' }))

    dialog = await open()
    await act(async () => fireEvent.change(within(dialog).getByLabelText('النوع'), { target: { value: 'RestrictedBalance' } }))
    expect(within(dialog).queryByLabelText('لوين دخلت المصاري')).not.toBeInTheDocument()
  })

  it('asks the deputy again when the student pays more on a commission of the amount paid', async () => {
    const calls: Call[] = []
    const more: CommissionDetail = {
      ...base, status: 'Confirmed', base: 'AmountPaid', calculated: 1800, gross: 900, total: 900, confirmedAmount: 900, entitlement: 900,
      outstanding: 900, needsReconfirmation: true, canReview: true,
    }
    mockApi({ signedIn: admin, routes: routes(calls, more) })
    await renderApp('/commissions/c1')
    expect(await screen.findByText(/الطالب دفع زيادة بعد التأكيد/, {}, slow)).toHaveTextContent('$1,800')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'أكّد المبلغ الجديد' })))
    const dialog = screen.getByRole('dialog')
    expect(within(dialog).getByLabelText('المبلغ المؤكد')).toHaveValue('1800')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أكّد العمولة' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/confirm'))?.body).toEqual({ amount: 1800, note: null }))
  })

  it('a refusal opens a claim that only the deputy or the CEO decides', async () => {
    const calls: Call[] = []
    const confirmed: CommissionDetail = { ...base, status: 'Confirmed', confirmedAmount: 2000, canReview: true }
    mockApi({
      signedIn: admin,
      routes: routes(calls, confirmed, (c, call) =>
        call.url.endsWith('/claims')
          ? {
              ...c,
              status: 'UnderReview',
              claims: [
                {
                  id: 'k1',
                  reason: 'PartnerRejected',
                  details: 'الجامعة رفضت',
                  statusBefore: 'Confirmed',
                  openedBy: 'سارة',
                  openedAt: '2026-12-15T10:00:00Z',
                  decision: null,
                  approvedLoss: null,
                  recoverFromAgent: false,
                  decisionNote: null,
                  decidedBy: null,
                  decidedAt: null,
                },
              ],
            }
          : { ...c, status: 'Closed' },
      ),
    })
    await renderApp('/commissions/c1')
    const target3 = await screen.findByRole('button', { name: 'افتح مطالبة مراجعة' }, slow)
    await act(async () => fireEvent.click(target3))
    let dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('شو صار؟'), { target: { value: 'الجامعة رفضت' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/claims'))?.body).toEqual({ reason: 'PartnerRejected', details: 'الجامعة رفضت' }))
    expect(await screen.findByText(/في مطالبة مراجعة مفتوحة/, {}, slow)).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'قرّر' })))
    dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'خسارة معتمدة' })))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('الخسارة المعتمدة'), { target: { value: '2000' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('checkbox', { name: /تنسترد من الوكيل/ })))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('شرح القرار'), { target: { value: 'خسارة' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/claims/k1/decide'))?.body).toEqual({
        decision: 'LossApproved',
        approvedLoss: 2000,
        recoverFromAgent: true,
        note: 'خسارة',
      }),
    )
  })

  it('is in the menu only for those who manage commissions', async () => {
    mockApi({ signedIn: admin, routes: routes([], base) })
    const { unmount } = await renderApp('/')
    expect(await screen.findByRole('link', { name: 'عمولات إيفرست' }, slow)).toBeInTheDocument()
    unmount()
    vi.unstubAllGlobals()

    mockApi({ signedIn: staff, routes: [] })
    await renderApp('/')
    await waitFor(() => expect(screen.getByRole('link', { name: 'الرئيسية' })).toBeInTheDocument(), slow)
    expect(screen.queryByRole('link', { name: 'عمولات إيفرست' })).not.toBeInTheDocument()
  })
})
