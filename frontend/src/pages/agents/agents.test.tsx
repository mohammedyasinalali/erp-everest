import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AgentListItem, AgentProfile, AgentsSummary, InstallmentRow } from '../../agents/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const ahmad: AgentListItem = {
  id: 'ahmad',
  fullName: 'أحمد العلي',
  city: 'إسطنبول',
  country: 'تركيا',
  phone: '+90 532 000 12 34',
  status: 'Active',
  studentCount: 14,
  missingReceipts: 2,
  pendingReview: 1,
  commissionsDue: [{ amount: 1150, currency: 'USD' }],
  market: { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı' },
  owner: { id: 'owner-1', name: 'سمر المسؤولة' },
  limited: false,
}

const khaled: AgentListItem = {
  ...ahmad,
  id: 'khaled',
  fullName: 'خالد العمر',
  city: 'بغداد',
  status: 'Suspended',
  missingReceipts: 0,
  pendingReview: 0,
  commissionsDue: [],
}

const summary: AgentsSummary = {
  activeAgents: 42,
  suspendedAgents: 3,
  pendingReview: 4,
  missingReceipts: 7,
  agentsWithMissingReceipts: 5,
  commissionsDue: [{ amount: 6250, currency: 'USD' }],
}

const profile: AgentProfile = {
  id: 'ahmad',
  fullName: 'أحمد العلي',
  country: 'تركيا',
  city: 'إسطنبول',
  phone: '+90 532 000 12 34',
  email: null,
  status: 'Active',
  contractStartsOn: '2026-07-12',
  contractEndsOn: '2027-06-30',
  notes: null,
  logins: [],
  contacts: [],
  parent: null,
  subAgents: [],
  studentCount: 14,
  newStudentsThisMonth: 2,
  missingReceipts: 2,
  pendingReview: 1,
  dueCommissionCount: 3,
  commissionsDue: [{ amount: 1150, currency: 'USD' }],
  installmentCount: 3,
  documentCount: 1,
  commissionCount: 2,
  market: { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı' },
  owner: { id: 'owner-1', name: 'سمر المسؤولة' },
  owners: [
    {
      owner: { id: 'owner-1', name: 'سمر المسؤولة' },
      startedAt: '2026-07-12T09:00:00Z',
      endedAt: null,
      reason: null,
      appliesFromYear: 2026,
      approvedBy: null,
    },
  ],
  pendingTransfer: null,
  canTransfer: false,
  canApproveTransfer: false,
  canChangeMarket: true, canSeeRates: false,
}

const file = { id: 'f1', fileName: 'decont.pdf', contentType: 'application/pdf', sizeBytes: 100 }

const installments: InstallmentRow[] = [
  {
    id: 'i1',
    studentName: 'عمر الشامي',
    universityName: 'بهتشه شهير',
    number: 1,
    amount: { amount: 2100, currency: 'USD' },
    dueOn: '2026-11-05',
    status: 'PendingReview',
    daysOverdue: 0,
    latestReceipt: {
      id: 'r1',
      paidOn: '2026-11-14',
      amountPaid: { amount: 2100, currency: 'USD' },
      submittedAt: '2026-11-10T10:00:00Z',
      status: 'Pending',
      rejectionReason: null,
      reviewedAt: null,
      file,
    },
  },
  {
    id: 'i2',
    studentName: 'يوسف كردي',
    universityName: 'إستنبول آيدن',
    number: 1,
    amount: { amount: 1600, currency: 'USD' },
    dueOn: '2026-10-01',
    status: 'AwaitingReceipt',
    daysOverdue: 45,
    latestReceipt: null,
  },
  {
    id: 'i3',
    studentName: 'رهف منصور',
    universityName: 'أوزيين',
    number: 1,
    amount: { amount: 1900, currency: 'EUR' },
    dueOn: '2026-11-01',
    status: 'Rejected',
    daysOverdue: 15,
    latestReceipt: {
      id: 'r3',
      paidOn: '2026-10-30',
      amountPaid: { amount: 1900, currency: 'EUR' },
      submittedAt: '2026-11-01T10:00:00Z',
      status: 'Rejected',
      rejectionReason: 'الصورة مو واضحة',
      reviewedAt: '2026-11-02T10:00:00Z',
      file,
    },
  },
]

/** Routes for one agent's screens; records POSTs so tests can check what was sent. */
function agentRoutes(posts: { url: string; body: unknown }[], overrides: Route[] = []): Route[] {
  return [
    ...overrides,
    (url, method, init) => {
      if (method !== 'POST' && method !== 'PUT') return undefined
      posts.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return undefined
    },
    (url) =>
      url.endsWith('/api/markets')
        ? json([{ ...ahmad.market!, isActive: true, isFounder: false, canAddAgents: true, agents: 1, employees: 1 }])
        : undefined,
    (url) => (url.includes('/agents/summary') ? json(summary) : undefined),
    (url) => (/\/api\/agents\?/.test(url) ? json(url.includes('Suspended') ? [khaled] : [ahmad, khaled]) : undefined),
    (url) => (url.endsWith('/agents/ahmad') ? json(profile) : undefined),
    (url) => (url.endsWith('/agents/missing') ? json({ title: 'Not Found' }, 404) : undefined),
    (url) => (url.endsWith('/ahmad/installments') ? json(installments) : undefined),
    (url) =>
      url.endsWith('/ahmad/documents')
        ? json({
            documents: [
              { id: 'd1', type: 'AgencyContract', title: 'عقد الوكالة', uploadedAt: '2026-07-12T10:00:00Z', file },
            ],
            missingRequired: ['BankDetails'],
          })
        : undefined,
    (url, method) =>
      url.endsWith('/ahmad/commissions') && method === 'GET'
        ? json({
            rows: [
              { id: 'c1', enrollmentId: 'e1', studentId: 's1', studentName: 'عمر الشامي', universityName: 'بهتشه شهير', amount: { amount: 450, currency: 'USD' }, status: 'Due', paidOn: null, enteredBy: null, approvedBy: null, canApprove: false, everestCommission: null, difference: null, everestReducedOn: null, everestUnderReview: false, remaining: 450, obligationId: 'o1' },
              { id: 'c2', enrollmentId: 'e2', studentId: 's2', studentName: 'يوسف كردي', universityName: 'إستنبول آيدن', amount: { amount: 400, currency: 'USD' }, status: 'Paid', paidOn: '2026-09-01', enteredBy: null, approvedBy: null, canApprove: false, everestCommission: null, difference: null, everestReducedOn: null, everestUnderReview: false, remaining: 0, obligationId: null },
              { id: 'c3', enrollmentId: 'e3', studentId: 's3', studentName: 'ليان حداد', universityName: 'ألتن باش', amount: { amount: 700, currency: 'USD' }, status: 'Entered', paidOn: null, enteredBy: 'مسؤول الوكيل', approvedBy: null, canApprove: true, everestCommission: { amount: 600, currency: 'USD' }, difference: { amount: 100, currency: 'USD' }, everestReducedOn: '2026-11-10', everestUnderReview: false, remaining: 700, obligationId: null },
            ],
            canEnter: true,
            canRequestPayout: true,
            canApprovePayout: true,
          })
        : undefined,
    (url) =>
      url.includes('/receipts/') || url.includes('/commission/approve')
        ? json({})
        : url.includes('/request-payout') || url.includes('/approve-payout')
          ? json({ count: 1, total: [{ amount: 450, currency: 'USD' }], held: 0 })
          : undefined,
  ]
}

describe('Agents list', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the summary cards and one row per agent like the mockup', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents')

    expect(await screen.findByRole('heading', { name: 'الوكلاء', level: 1 })).toBeInTheDocument()
    expect(await screen.findByText('$6,250')).toBeInTheDocument()
    expect(screen.getByText('عند 5 وكلاء')).toBeInTheDocument()

    const row = (await screen.findByText('أحمد العلي')).closest('tr')!
    expect(within(row).getByText('2 ناقصين')).toBeInTheDocument()
    expect(within(row).getByText('$1,150')).toBeInTheDocument()
    const suspended = screen.getByText('خالد العمر').closest('tr')!
    expect(within(suspended).getByText('موقوف')).toBeInTheDocument()
    expect(within(suspended).getByText('$0')).toBeInTheDocument()
  })

  it('asks the API for the chosen filter', async () => {
    const fetchMock = mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents')
    const chip = await screen.findByRole('button', { name: 'موقوفين' })
    await act(async () => fireEvent.click(chip))

    expect(chip).toHaveAttribute('aria-pressed', 'true')
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('filter=Suspended'))).toBe(true)
    await vi.waitFor(() => expect(screen.queryByText('أحمد العلي')).not.toBeInTheDocument())
  })

  it('opens the agent profile when a row is clicked', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    const { router } = await renderApp('/agents')
    const name = await screen.findByText('أحمد العلي')
    await act(async () => fireEvent.click(name.closest('tr')!))
    expect(await screen.findByText('العقد لحد 30 حزيران 2027')).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/agents/ahmad')
  })
})

describe('Agent profile', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists installments with the right receipt status', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents/ahmad')

    const pending = (await screen.findByText('عمر الشامي')).closest('tr')!
    expect(within(pending).getByText('بانتظار التأكيد')).toBeInTheDocument()
    expect(within(pending).getByRole('button', { name: 'تأكيد' })).toBeInTheDocument()
    expect(within(pending).getByRole('link', { name: 'عرض' })).toHaveAttribute('href', '/api/files/f1')

    const missing = screen.getByText('يوسف كردي').closest('tr')!
    expect(within(missing).getByText('ما انرفع · 45 يوم')).toBeInTheDocument()
    expect(within(missing).queryByRole('button')).not.toBeInTheDocument()

    const rejected = screen.getByText('رهف منصور').closest('tr')!
    expect(within(rejected).getByText('مرفوض: الصورة مو واضحة')).toBeInTheDocument()
    expect(within(rejected).getByText('€1,900')).toBeInTheDocument()
  })

  it("shows receipts and papers to someone who only sees the agent, with nothing to decide or add", async () => {
    mockApi({ signedIn: { ...staff, position: 'Marketing' }, routes: agentRoutes([]) })
    await renderApp('/agents/ahmad')

    // The receipt opens; confirming or rejecting it is for those who record payments.
    const pending = (await screen.findByText('عمر الشامي')).closest('tr')!
    expect(within(pending).getByText('بانتظار التأكيد')).toBeInTheDocument()
    expect(within(pending).getByRole('link', { name: 'عرض' })).toBeInTheDocument()
    expect(within(pending).queryByRole('button')).not.toBeInTheDocument()

    // The papers are listed, the missing one too; filing one is for those who manage agents.
    await act(async () => fireEvent.click(screen.getByRole('tab', { name: /الأوراق/ })))
    const missing = (await screen.findByText('معلومات الحساب البنكي')).closest('.doc')!
    expect(within(missing as HTMLElement).getByText('ناقصة')).toBeInTheDocument()
    expect(within(missing as HTMLElement).queryByRole('button')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'رفع ورقة' })).not.toBeInTheDocument()
  })

  it('confirms a receipt', async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: agentRoutes(posts) })
    await renderApp('/agents/ahmad')
    const button = await screen.findByRole('button', { name: 'تأكيد' })
    await act(async () => fireEvent.click(button))
    expect(posts.map((p) => p.url)).toContain('/api/receipts/r1/confirm')
  })

  it('rejects a receipt only with a reason', async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: agentRoutes(posts) })
    await renderApp('/agents/ahmad')
    const row = (await screen.findByText('عمر الشامي')).closest('tr')!
    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'رفض' })))

    const dialog = await screen.findByRole('dialog')
    const submit = within(dialog).getByRole('button', { name: 'رفض' })
    await act(async () => fireEvent.click(submit))
    expect(posts.some((p) => p.url.includes('/reject'))).toBe(false)
    const reason = within(dialog).getByRole('textbox', { name: 'سبب الرفض' })
    expect(reason).toHaveAccessibleDescription('هالحقل لازم.')

    fireEvent.change(reason, { target: { value: 'المبلغ ناقص' } })
    await act(async () => fireEvent.click(submit))
    expect(posts).toContainEqual({ url: '/api/receipts/r1/reject', body: { reason: 'المبلغ ناقص' } })
  })

  it('tells the user when someone else already reviewed the receipt', async () => {
    mockApi({
      signedIn: admin,
      routes: agentRoutes(
        [],
        [(url) => (url.endsWith('/r1/confirm') ? json({ title: 'x', code: 'already_reviewed' }, 409) : undefined)],
      ),
    })
    await renderApp('/agents/ahmad')
    const button = await screen.findByRole('button', { name: 'تأكيد' })
    await act(async () => fireEvent.click(button))
    expect(await screen.findByRole('alert')).toHaveTextContent('حدا تاني راجع هالديكونت قبلك')
  })

  it('flags missing required documents', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /الأوراق/ })
    await act(async () => fireEvent.click(tab))

    const missing = (await screen.findByText('معلومات الحساب البنكي')).closest('.doc')!
    expect(missing).toHaveClass('missing')
    expect(within(missing as HTMLElement).getByText('ناقصة')).toBeInTheDocument()
    expect(screen.getByText('عقد الوكالة')).toBeInTheDocument()
  })

  it('asks for the payout of due commissions after confirming', async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: agentRoutes(posts) })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /العمولات/ })
    await act(async () => fireEvent.click(tab))

    const ask = await screen.findByRole('button', { name: 'طلب صرف المستحقة' })
    // Nothing was asked for yet, so there is nothing for the CEO to approve.
    expect(screen.getByRole('button', { name: 'الموافقة على الصرف' })).toBeDisabled()
    await act(async () => fireEvent.click(ask))
    const dialog = await screen.findByRole('dialog')
    expect(dialog).toHaveTextContent('$450')
    expect(dialog).not.toHaveTextContent('$700')
    expect(posts.some((p) => p.url.includes('request-payout'))).toBe(false)

    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إرسال الطلب' })))
    expect(posts.map((p) => p.url)).toContain('/api/agents/ahmad/commissions/request-payout')
  })

  it('pays what is left of the asked commissions from the safe the CEO chooses', async () => {
    const posts: { url: string; body: unknown }[] = []
    const asked = {
      id: 'c1', enrollmentId: 'e1', studentId: 's1', studentName: 'عمر الشامي', universityName: 'بهتشه شهير', amount: { amount: 1000, currency: 'USD' },
      status: 'PayoutRequested', paidOn: null, enteredBy: null, approvedBy: null, canApprove: false, everestCommission: null, difference: null,
      everestReducedOn: null, everestUnderReview: false, remaining: 600, obligationId: 'o1',
    }
    const euros = { ...asked, id: 'c4', enrollmentId: 'e4', studentName: 'رهف منصور', amount: { amount: 300, currency: 'EUR' }, remaining: 300 }
    const place = (id: string, name: string, currency: string, balance: number) => ({ id, name, currency, balance, closedOn: null })
    mockApi({
      signedIn: admin,
      routes: agentRoutes(posts, [
        (url, method) =>
          url.endsWith('/ahmad/commissions') && method === 'GET'
            ? json({ rows: [asked, euros], canEnter: true, canRequestPayout: true, canApprovePayout: true })
            : undefined,
        (url) =>
          url.endsWith('/api/treasury')
            ? json({ locations: [place('safe', 'الخزنة', 'USD', 5000), place('small', 'عهدة', 'USD', 100), place('eur', 'حساب يورو', 'EUR', 900)] })
            : undefined,
      ]),
    })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /العمولات/ })
    await act(async () => fireEvent.click(tab))
    const row = (await screen.findByText('عمر الشامي')).closest('tr')!
    expect(row).toHaveTextContent('باقي $600 بعد المقاصة')

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'الموافقة على الصرف' })))
    const dialog = await screen.findByRole('dialog')
    expect(dialog).toHaveTextContent('$600')
    await waitFor(() => expect(within(dialog).getByRole('option', { name: /الخزنة/ })).toBeInTheDocument())
    // A safe that doesn't hold enough can't be chosen.
    expect(within(dialog).getByRole('option', { name: /عهدة/ })).toBeDisabled()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'تأكيد الدفع' })))
    // Everything missing is marked at once, each under its own field.
    for (const from of within(dialog).getAllByRole('combobox', { name: /^ادفع/ })) {
      expect(from).toHaveAccessibleDescription('اختار من الخيارات.')
    }
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/صلّح هالحقول: ادفع .*600 من، ادفع .*300.* من/)
    expect(posts.some((p) => p.url.endsWith('/approve-payout'))).toBe(false)

    await act(async () => fireEvent.change(within(dialog).getByRole('combobox', { name: 'ادفع $600 من' }), { target: { value: 'safe' } }))
    await act(async () => fireEvent.change(within(dialog).getByRole('combobox', { name: /ادفع .*300.* من/ }), { target: { value: 'eur' } }))
    await act(async () => fireEvent.change(within(dialog).getByRole('textbox', { name: 'كم EUR بالدولار' }), { target: { value: '0.9' } }))
    // The payout is the agent's: who took it in hand is written only when that was someone else.
    const takenBy = within(dialog).getByRole('textbox', { name: 'مين استلم المبلغ، إذا مو الوكيل نفسه (اختياري)' })
    expect(takenBy).not.toBeRequired()
    await act(async () => fireEvent.change(takenBy, { target: { value: ' أخو الوكيل ' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'تأكيد الدفع' })))
    await waitFor(() =>
      expect(posts.find((p) => p.url.endsWith('/approve-payout'))?.body).toEqual({
        from: [
          { currency: 'USD', locationId: 'safe', usdRate: null },
          { currency: 'EUR', locationId: 'eur', usdRate: 0.9 },
        ],
        note: null,
        actualRecipient: 'أخو الوكيل',
      }),
    )
  })

  it('takes a payout request back, from a link that names the tab, and shows a paid share above Everest\'s commission', async () => {
    const posts: { url: string; body: unknown }[] = []
    const row = { enrollmentId: 'e1', studentId: 's1', universityName: 'بهتشه شهير', paidOn: null, enteredBy: null, approvedBy: null, canApprove: false, everestReducedOn: null, everestUnderReview: false }
    mockApi({
      signedIn: admin,
      routes: agentRoutes(posts, [
        (url, method) =>
          url.endsWith('/ahmad/commissions') && method === 'GET'
            ? json({
                rows: [
                  { ...row, id: 'c1', studentName: 'عمر الشامي', amount: { amount: 450, currency: 'USD' }, status: 'PayoutRequested', everestCommission: null, difference: null, remaining: 450, obligationId: 'o1' },
                  { ...row, id: 'c2', studentName: 'يوسف كردي', amount: { amount: 1000, currency: 'USD' }, status: 'Paid', paidOn: '2026-09-01', everestCommission: { amount: 800, currency: 'USD' }, difference: { amount: 200, currency: 'USD' }, everestReducedOn: '2026-11-12', remaining: 0, obligationId: 'o2' },
                ],
                canEnter: false,
                canRequestPayout: true,
                canApprovePayout: false,
                canWithdrawPayout: true,
              })
            : undefined,
        (url) => {
          if (!url.includes('/withdraw-payout')) return undefined
          // Answered here, before the route that records what was sent.
          posts.push({ url, body: undefined })
          return json({ count: 1, total: [{ amount: 450, currency: 'USD' }], held: 0 })
        },
      ]),
    })
    // A notification about a share links to the tab itself.
    await renderApp('/agents/ahmad#commissions')
    const back = await screen.findByRole('button', { name: 'سحب طلب الصرف' })
    // R05-02: Everest's commission went down after the payout, and the difference still shows.
    expect((await screen.findByText('يوسف كردي')).closest('tr')).toHaveTextContent('أعلى من عمولة إيفرست بـ $200')

    await act(async () => fireEvent.click(back))
    const dialog = await screen.findByRole('dialog')
    expect(dialog).toHaveTextContent('$450')
    expect(posts.some((p) => p.url.includes('withdraw-payout'))).toBe(false)
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سحب الطلب' })))
    expect(posts.map((p) => p.url)).toContain('/api/agents/ahmad/commissions/withdraw-payout')
  })

  it('asks for a payout in euros, and takes it back, without the rate only paying needs', async () => {
    const posts: { url: string; body: unknown }[] = []
    const euros = (status: string) => ({
      rows: [
        { id: 'c1', enrollmentId: 'e1', studentId: 's1', studentName: 'رهف منصور', universityName: 'أوزيين', amount: { amount: 300, currency: 'EUR' }, status, paidOn: null, enteredBy: null, approvedBy: null, canApprove: false, everestCommission: null, difference: null, everestReducedOn: null, everestUnderReview: false, remaining: 300, obligationId: 'o1' },
      ],
      canEnter: false,
      canRequestPayout: true,
      canApprovePayout: false,
      canWithdrawPayout: status === 'PayoutRequested',
    })
    for (const [status, button, confirm, path] of [
      ['Due', 'طلب صرف المستحقة', 'إرسال الطلب', 'request-payout'],
      ['PayoutRequested', 'سحب طلب الصرف', 'سحب الطلب', 'withdraw-payout'],
    ]) {
      mockApi({
        signedIn: admin,
        routes: agentRoutes(posts, [
          (url, method) => (url.endsWith('/ahmad/commissions') && method === 'GET' ? json(euros(status)) : undefined),
          (url) => {
            if (!url.includes('/withdraw-payout')) return undefined
            posts.push({ url, body: undefined })
            return json({ count: 1, total: [{ amount: 300, currency: 'EUR' }], held: 0 })
          },
        ]),
      })
      const { unmount } = await renderApp('/agents/ahmad#commissions')
      const open = await screen.findByRole('button', { name: button })
      await act(async () => fireEvent.click(open))
      await act(async () => fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: confirm })))
      expect(posts.map((p) => p.url)).toContain(`/api/agents/ahmad/commissions/${path}`)
      unmount()
    }
  })

  it('offers taking a request back only to whoever may', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents/ahmad#commissions')
    await screen.findByRole('button', { name: 'طلب صرف المستحقة' })
    expect(screen.queryByRole('button', { name: 'سحب طلب الصرف' })).not.toBeInTheDocument()
  })

  it('marks the share of a cancelled registration and asks no payout for it', async () => {
    const held = {
      id: 'c1', enrollmentId: 'e1', studentId: 's1', studentName: 'عمر الشامي', universityName: 'بهتشه شهير', amount: { amount: 450, currency: 'USD' },
      status: 'Due', paidOn: null, enteredBy: null, approvedBy: null, canApprove: false, everestCommission: null, difference: null,
      everestReducedOn: null, everestUnderReview: false, remaining: 450, obligationId: null, registrationCancelled: true,
    }
    const paid = { ...held, id: 'c2', enrollmentId: 'e2', studentName: 'يوسف كردي', status: 'Paid', paidOn: '2026-09-01', remaining: 0, difference: { amount: 450, currency: 'USD' } }
    mockApi({
      signedIn: admin,
      routes: agentRoutes([], [
        (url, method) =>
          url.endsWith('/ahmad/commissions') && method === 'GET'
            ? json({ rows: [held, paid], canEnter: true, canRequestPayout: true, canApprovePayout: true })
            : undefined,
      ]),
    })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /العمولات/ })
    await act(async () => fireEvent.click(tab))

    expect((await screen.findByText('عمر الشامي')).closest('tr')!).toHaveTextContent('التسجيل ملغي')
    // Nothing is owed on it, so there is nothing to ask a payout for.
    expect(screen.getByRole('button', { name: 'طلب صرف المستحقة' })).toBeDisabled()
    // What was already paid on a cancelled registration is a difference to review, in its own words.
    expect(screen.getByText('يوسف كردي').closest('tr')!).toHaveTextContent(/مدفوعة أو داخلة بمقاصة على تسجيل ملغي/)
  })

  it('says why a share waits: Everest has no commission of its own yet', async () => {
    mockApi({
      signedIn: admin,
      routes: agentRoutes([], [
        (url) => (url.includes('/commission/approve') ? json({ title: 'x', code: 'everest_commission_missing' }, 409) : undefined),
      ]),
    })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /العمولات/ })
    await act(async () => fireEvent.click(tab))
    await act(async () => fireEvent.click(await screen.findByRole('button', { name: 'اعتماد' })))
    expect(await screen.findByText(/عمولة إيفرست على هالتسجيل لسا مو معروفة/)).toBeInTheDocument()
  })

  it("shows a share above Everest's commission as a difference and lets accounting approve it", async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: agentRoutes(posts) })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /العمولات/ })
    await act(async () => fireEvent.click(tab))

    const row = (await screen.findByText('ليان حداد')).closest('tr')!
    expect(row).toHaveTextContent('بانتظار اعتماد المحاسبة')
    expect(row).toHaveTextContent('أدخلها مسؤول الوكيل')
    expect(row).toHaveTextContent('أعلى من عمولة إيفرست بـ $100')
    expect(screen.getByRole('columnheader', { name: 'عمولة إيفرست' })).toBeInTheDocument()

    await act(async () => fireEvent.click(within(row as HTMLElement).getByRole('button', { name: 'اعتماد' })))
    expect(posts.map((p) => p.url)).toContain('/api/enrollments/e3/commission/approve')
  })

  it('refreshes the badges, dashboard and students after a receipt is confirmed', async () => {
    const fetchMock = mockApi({ signedIn: admin, routes: agentRoutes([]) })
    const { queryClient } = await renderApp('/agents/ahmad')
    const button = await screen.findByRole('button', { name: 'تأكيد' })
    await waitFor(() => expect(fetchMock.mock.calls.some(([u]) => String(u).endsWith('/api/nav/counts'))).toBe(true))
    queryClient.setQueryData(['students', 's1'], { id: 's1' })
    queryClient.setQueryData(['dashboard'], {})
    const navCalls = () => fetchMock.mock.calls.filter(([u]) => String(u).endsWith('/api/nav/counts')).length
    const before = navCalls()

    await act(async () => fireEvent.click(button))
    await waitFor(() => expect(navCalls()).toBeGreaterThan(before))
    expect(queryClient.getQueryState(['students', 's1'])?.isInvalidated).toBe(true)
    expect(queryClient.getQueryState(['dashboard'])?.isInvalidated).toBe(true)
  })

  it('keeps the pay dialog open and shows the error when paying fails', async () => {
    mockApi({
      signedIn: admin,
      routes: agentRoutes([], [(url) => (url.includes('request-payout') ? json({ title: 'x' }, 500) : undefined)]),
    })
    await renderApp('/agents/ahmad')
    const tab = await screen.findByRole('tab', { name: /العمولات/ })
    await act(async () => fireEvent.click(tab))
    const pay = await screen.findByRole('button', { name: 'طلب صرف المستحقة' })
    await act(async () => fireEvent.click(pay))
    const dialog = await screen.findByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إرسال الطلب' })))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent('ما زبط الحفظ')
    expect(screen.getByRole('dialog')).toBe(dialog)
  })

  it('shows an error when suspending fails and keeps the dialog open', async () => {
    mockApi({
      signedIn: admin,
      routes: agentRoutes([], [(url) => (url.endsWith('/agents/ahmad/suspend') ? json({ title: 'x' }, 500) : undefined)]),
    })
    await renderApp('/agents/ahmad')
    const suspend = await screen.findByRole('button', { name: 'إيقاف الوكيل' })
    await act(async () => fireEvent.click(suspend))
    const dialog = await screen.findByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إيقاف الوكيل' })))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('ما زبط الحفظ')
  })

  it('moves between tabs with the arrow keys, mirrored in Arabic', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents/ahmad')
    const first = await screen.findByRole('tab', { name: /الأقساط/ })
    const tabs = screen.getAllByRole('tab')
    for (const tab of tabs) {
      // Each tab controls a panel that exists.
      expect(document.getElementById(tab.getAttribute('aria-controls')!)).toHaveAttribute('role', 'tabpanel')
    }
    expect(first).toHaveAttribute('tabindex', '0')
    expect(tabs[1]).toHaveAttribute('tabindex', '-1')

    first.focus()
    // RTL: the next tab is to the left.
    await act(async () => fireEvent.keyDown(first, { key: 'ArrowLeft' }))
    expect(tabs[1]).toHaveAttribute('aria-selected', 'true')
    expect(tabs[1]).toHaveFocus()
    await act(async () => fireEvent.keyDown(tabs[1], { key: 'ArrowRight' }))
    expect(first).toHaveFocus()
    await act(async () => fireEvent.keyDown(first, { key: 'End' }))
    expect(tabs[tabs.length - 1]).toHaveFocus()
    expect(screen.getByRole('tabpanel')).toHaveAttribute('aria-labelledby', tabs[tabs.length - 1].id)
    await act(async () => fireEvent.keyDown(tabs[tabs.length - 1], { key: 'Home' }))
    expect(first).toHaveAttribute('aria-selected', 'true')
  })

  it('shows not found for an unknown agent', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents/missing')
    expect(await screen.findByRole('heading', { name: 'الصفحة مو موجودة' })).toBeInTheDocument()
  })
})

describe('Agent logo', () => {
  afterEach(() => vi.unstubAllGlobals())

  function logoRoutes(calls: { url: string; method: string; file?: unknown }[]): Route {
    return (url, method, init) => {
      if (!url.endsWith('/logo') || method === 'GET') return undefined
      calls.push({ url, method, file: init?.body instanceof FormData ? init.body.get('file') : undefined })
      return new Response(null, { status: 204 })
    }
  }

  it('agent form uploads a logo after saving', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:logo')
    const calls: { url: string; method: string; file?: unknown }[] = []
    mockApi({ signedIn: admin, routes: agentRoutes([], [logoRoutes(calls)]) })
    await renderApp('/agents/ahmad')
    const edit = await screen.findByRole('button', { name: 'تعديل' })
    await act(async () => fireEvent.click(edit))
    const dialog = screen.getByRole('dialog', { name: 'تعديل بيانات الوكيل' })
    const png = new File(['png'], 'logo.png', { type: 'image/png' })
    fireEvent.change(within(dialog).getByLabelText('اللوغو'), { target: { files: [png] } })
    expect(within(dialog).getByRole('img', { name: 'اللوغو' })).toHaveAttribute('src', 'blob:logo')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    await waitFor(() => expect(calls).toEqual([{ url: '/api/agents/ahmad/logo', method: 'PUT', file: png }]))
  })

  it('refuses a logo that is too big or not an image', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents/ahmad')
    const edit = await screen.findByRole('button', { name: 'تعديل' })
    await act(async () => fireEvent.click(edit))
    const dialog = screen.getByRole('dialog', { name: 'تعديل بيانات الوكيل' })
    fireEvent.change(within(dialog).getByLabelText('اللوغو'), { target: { files: [new File(['%PDF'], 'x.pdf', { type: 'application/pdf' })] } })
    expect(within(dialog).getByText(/PNG أو JPG أو WebP/)).toBeInTheDocument()
  })

  it('removes the logo', async () => {
    const calls: { url: string; method: string; file?: unknown }[] = []
    mockApi({
      signedIn: admin,
      routes: agentRoutes([], [logoRoutes(calls), (url) => (url.endsWith('/agents/ahmad') ? json({ ...profile, hasLogo: true }) : undefined)]),
    })
    await renderApp('/agents/ahmad')
    const edit = await screen.findByRole('button', { name: 'تعديل' })
    await act(async () => fireEvent.click(edit))
    const dialog = screen.getByRole('dialog', { name: 'تعديل بيانات الوكيل' })
    expect(within(dialog).getByRole('img', { name: 'اللوغو' })).toHaveAttribute('src', '/api/agents/ahmad/logo')
    fireEvent.click(within(dialog).getByRole('button', { name: 'شيل اللوغو' }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls).toEqual([{ url: '/api/agents/ahmad/logo', method: 'DELETE', file: undefined }]))
  })
})

describe('Contact buttons', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('agents list and profile offer WhatsApp and a call', async () => {
    mockApi({ signedIn: admin, routes: agentRoutes([]) })
    await renderApp('/agents')
    const row = (await screen.findByText('أحمد العلي')).closest('tr')!
    expect(within(row).getByRole('link', { name: 'واتساب أحمد العلي' })).toHaveAttribute('href', 'https://wa.me/905320001234')
    expect(within(row).getByRole('link', { name: 'اتصال بـ أحمد العلي' })).toHaveAttribute('href', 'tel:+905320001234')
  })

  it('loads the task form lists only when the task dialog opens', async () => {
    const fetchMock = mockApi({
      signedIn: admin,
      routes: agentRoutes(
        [],
        [
          (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: '1', name: 'محمد' }]) : undefined),
          (url) => (url.includes('/api/students?') ? json([]) : undefined),
        ],
      ),
    })
    await renderApp('/agents/ahmad')
    const add = await screen.findByRole('button', { name: '+ مهمة' })
    await screen.findByText('عمر الشامي') // the installments tab has loaded
    const asked = (part: string) => fetchMock.mock.calls.some(([u]) => String(u).includes(part))
    expect(asked('/api/tasks/assignees')).toBe(false)
    expect(asked('/api/students?')).toBe(false)
    expect(asked('/api/agents?')).toBe(false)

    await act(async () => fireEvent.click(add))
    await waitFor(() => expect(asked('/api/tasks/assignees')).toBe(true))
    expect(asked('/api/agents?')).toBe(true)
  })

  it('adds a task about the agent from their profile', async () => {
    const calls: { url: string; body: unknown }[] = []
    mockApi({
      signedIn: admin,
      routes: agentRoutes(calls, [
        (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: '1', name: 'محمد' }]) : undefined),
        (url, method, init) => {
          if (url !== '/api/tasks' || method !== 'POST') return undefined
          calls.push({ url, body: JSON.parse(String(init!.body)) })
          return json({}, 201)
        },
      ]),
    })
    await renderApp('/agents/ahmad')
    const add = await screen.findByRole('button', { name: '+ مهمة' })
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog', { name: 'مهمة جديدة' })
    expect(within(dialog).getByLabelText('مربوطة بـ')).toHaveValue('agent')
    fireEvent.change(within(dialog).getByLabelText('المهمة'), { target: { value: 'تابع العقد' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.some((c) => c.url === '/api/tasks')).toBe(true))
    expect(calls.find((c) => c.url === '/api/tasks')!.body).toMatchObject({ agentId: 'ahmad', studentId: null, department: 'Agents' })
  })
})
