import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { ClaimLog, ClaimRow, CommissionDetail, CommissionsPage, EvidenceRow } from '../../commissions/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const evidence = (condition: EvidenceRow['condition']): EvidenceRow => ({
  condition,
  provenOn: '2026-12-01',
  reference: 'REF-1',
  file: null,
  recordedBy: 'سارة',
  recordedAt: '2026-12-01T10:00:00Z',
})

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
  evidence: [evidence('PaymentProof')],
  applicationPapers: [{ fileId: 'f9', kind: 'StudentCertificate', name: 'belge.pdf' }],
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
  noRule: false,
  agent: 'مكتب دمشق',
}

const claim: ClaimRow = {
  id: 'k1',
  reason: 'PartnerRejected',
  details: 'الجامعة رفضت',
  statusBefore: 'Confirmed',
  openedBy: 'سارة',
  openedAt: '2026-12-15T10:00:00Z',
  decision: null,
  approvedLoss: null,
  recovery: null,
  decisionNote: null,
  decidedBy: null,
  decidedAt: null,
  files: [],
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

  it('finance proves conditions and must give a reason for an amount other than the agreement', async () => {
    const calls: Call[] = []
    mockApi({
      signedIn: admin,
      routes: routes(calls, base, (c, call) =>
        call.url.endsWith('/evidence') ? { ...c, evidence: [...c.evidence, evidence('EnrollmentConfirmed')], status: 'Met' } : c,
      ),
    })
    await renderApp('/commissions/c1')
    const conditions = await screen.findByRole('region', { name: 'شروط الاستحقاق' }, slow)
    expect(within(conditions).getByText('REF-1')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(conditions).getByRole('button', { name: 'سجّل الإثبات: التثبيت' })))
    const proof = screen.getByRole('dialog')
    await act(async () => fireEvent.click(within(proof).getByRole('button', { name: 'حفظ' })))
    expect(within(proof).getByLabelText(/المرجع أو الرقم/)).toHaveAccessibleDescription(/أرفق الإثبات أو اكتب مرجعه/)
    expect(calls.some((c) => c.url.endsWith('/evidence'))).toBe(false)
    await act(async () => fireEvent.change(within(proof).getByLabelText('ورقة من ملف الطلب'), { target: { value: 'f9' } }))
    await act(async () => fireEvent.change(within(proof).getByLabelText('تاريخ الإثبات'), { target: { value: '2026-12-05' } }))
    await act(async () => fireEvent.click(within(proof).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/evidence'))?.body).toEqual({ condition: 'EnrollmentConfirmed', provenOn: '2026-12-05', fileId: 'f9' }),
    )
    expect(await screen.findByText('كل الشروط تحققت. العمولة بانتظار مراجعة النائب.', {}, slow)).toBeInTheDocument()
    // Finance has no review button.
    expect(screen.queryByRole('button', { name: 'أكّد العمولة' })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'عدّل المبلغ' })))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('العمولة'), { target: { value: '2200' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const why = within(dialog).getByRole('textbox', { name: 'سبب الاختلاف عن الاتفاقية' })
    expect(why).toHaveAccessibleDescription(/اكتب السبب/)
    expect(calls.some((c) => c.method === 'PUT' && c.url.endsWith('/c1'))).toBe(false)

    await act(async () => fireEvent.change(why, { target: { value: 'اتفاق خاص' } }))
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
    const met: CommissionDetail = { ...base, status: 'Met', evidence: [evidence('PaymentProof'), evidence('EnrollmentConfirmed')], canReview: true }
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
    const amount = within(dialog).getByRole('textbox', { name: 'المبلغ' })
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'الخزنة الرئيسية' })).toBeInTheDocument())
    const into = within(dialog).getByRole('combobox', { name: 'لوين دخلت المصاري' })
    await act(async () => fireEvent.change(amount, { target: { value: '2500' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    // Everything wrong is said at once. Cash has to go somewhere, with its proof or why there's none.
    expect(amount).toHaveAccessibleDescription(/أكبر من الباقي/)
    expect(into).toHaveAccessibleDescription('اختار من الخيارات.')

    await act(async () => fireEvent.change(amount, { target: { value: '800' } }))
    await act(async () => fireEvent.change(into, { target: { value: 'l:safe' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const noProof = within(dialog).getByRole('textbox', { name: 'ليش ما في إثبات' })
    expect(noProof).toHaveAccessibleDescription('ارفع الإثبات أو اكتب ليش ما في.')
    expect(calls.some((c) => c.url.endsWith('/collections'))).toBe(false)

    await act(async () => fireEvent.change(noProof, { target: { value: 'الإشعار لاحقاً' } }))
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
          ? { ...c, status: 'UnderReview', claims: [claim] }
          : {
              ...c,
              status: 'Closed',
              claims: [{ ...claim, decision: 'LossApproved', approvedLoss: 2000, recovery: { amount: 500, recovered: 0, obligationId: 'o1', cancelled: false } }],
            },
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
    await act(async () => fireEvent.click(within(dialog).getByRole('checkbox', { name: /بيرجع من الوكيل/ })))
    const back = within(dialog).getByLabelText('المبلغ المسترد من الوكيل')
    await act(async () => fireEvent.change(back, { target: { value: '2500' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('شرح القرار'), { target: { value: 'خسارة' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(back).toHaveAccessibleDescription(/ما يتجاوز الخسارة/)
    await act(async () => fireEvent.change(back, { target: { value: '500' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/claims/k1/decide'))?.body).toEqual({
        decision: 'LossApproved',
        approvedLoss: 2000,
        recoverFromAgent: 500,
        note: 'خسارة',
      }),
    )
    expect(await screen.findByRole('link', { name: 'افتح الدين' }, slow)).toHaveAttribute('href', '/treasury/obligations/o1')
  })

  it('a commission already collected still takes a claim, and its loss waits for the money to go back', async () => {
    const calls: Call[] = []
    const collected: CommissionDetail = { ...base, status: 'Collected', confirmedAmount: 2000, collectedTotal: 2000, outstanding: 0, canReview: true }
    mockApi({ signedIn: admin, routes: routes(calls, collected, (c) => ({ ...c, status: 'UnderReview', claims: [claim] })) })
    await renderApp('/commissions/c1')
    // R05-04: the partner can ask back what it already paid.
    const open = await screen.findByRole('button', { name: 'افتح مطالبة مراجعة' }, slow)
    await act(async () => fireEvent.click(open))
    let dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.change(within(dialog).getByLabelText('شو صار؟'), { target: { value: 'الجامعة بتطالب بالمبلغ' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.some((c) => c.url.endsWith('/claims'))).toBe(true))

    const decide = await screen.findByRole('button', { name: 'قرّر' }, slow)
    await act(async () => fireEvent.click(decide))
    dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'خسارة معتمدة' })))
    expect(within(dialog).getByText(/اعكسوا بالخزنة يلي الجهة بتستردّه/)).toBeInTheDocument()
  })

  it('a commission written off with nothing collected has nothing left to claim', async () => {
    const closed: CommissionDetail = {
      ...base,
      status: 'Closed',
      confirmedAmount: 2000,
      losses: 2000,
      outstanding: 0,
      claims: [{ ...claim, decision: 'LossApproved', approvedLoss: 2000 }],
    }
    mockApi({ signedIn: admin, routes: routes([], closed) })
    await renderApp('/commissions/c1')
    await screen.findByText('الجامعة رفضت', {}, slow)
    expect(screen.queryByRole('button', { name: 'افتح مطالبة مراجعة' })).not.toBeInTheDocument()
  })

  it('a loss on a student without an agent has nobody to recover it from', async () => {
    const open: CommissionDetail = { ...base, status: 'UnderReview', agent: null, claims: [claim], canReview: true }
    mockApi({ signedIn: admin, routes: routes([], open) })
    await renderApp('/commissions/c1')
    const decide = await screen.findByRole('button', { name: 'قرّر' }, slow)
    await act(async () => fireEvent.click(decide))
    const dialog = screen.getByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: 'خسارة معتمدة' })))
    expect(within(dialog).getByLabelText('الخسارة المعتمدة')).toBeInTheDocument()
    expect(within(dialog).queryByRole('checkbox', { name: /الوكيل/ })).not.toBeInTheDocument()
  })

  it('the claims log is for those who decide claims', async () => {
    const calls: Call[] = []
    const log: ClaimLog = {
      items: [{ commissionId: 'c1', applicationCode: 'EVER-000001', student: base.student, partner: base.partner, currency: 'USD', claim }],
      hasMore: false,
      open: 1,
      totals: [{ currency: 'USD', losses: 300, toRecover: 200, recovered: 50 }],
    }
    const answers: Route[] = [
      (url, method) => {
        if (!url.includes('/api/commissions/claims?')) return undefined
        calls.push({ url, method, body: undefined })
        return json(log)
      },
      ...routes([], base),
    ]
    mockApi({ signedIn: admin, routes: answers })
    const { unmount } = await renderApp('/commissions')
    const link = await screen.findByRole('link', { name: 'سجل المطالبات' }, slow)
    await act(async () => fireEvent.click(link))
    expect(await screen.findByText('الجامعة رفضت', {}, slow)).toBeInTheDocument()
    expect(calls[0].url).toContain('open=true')
    await act(async () => fireEvent.change(screen.getByRole('combobox'), { target: { value: 'all' } }))
    await waitFor(() => expect(calls.some((c) => !c.url.includes('open='))).toBe(true))
    unmount()
    vi.unstubAllGlobals()

    // Finance manages commissions without deciding claims.
    mockApi({ signedIn: { ...staff, permissions: ['commissions.manage'] }, routes: answers })
    await renderApp('/commissions')
    expect(await screen.findByRole('link', { name: 'EVER-000001' }, slow)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'سجل المطالبات' })).not.toBeInTheDocument()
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
