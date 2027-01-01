import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { ApplicationDetail } from '../../applications/types'
import type { AgreementView, PartnerDetail, PartnerRow, RouteOption } from '../../partners/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const active: AgreementView = {
  id: 'v1',
  version: 1,
  status: 'Active',
  effectiveFrom: '2027-01-01',
  effectiveBasis: 'ApplicationDate',
  endsOn: null,
  currency: 'USD',
  base: 'TuitionFee',
  rateKind: 'Percent',
  rate: 15,
  rules: [],
  exclusive: false,
  discounts: [{ label: 'خصم مبكر', kind: 'Percent', value: 10 }],
  conditions: ['PaymentProof', 'EnrollmentConfirmed'],
  collection: 'Cash',
  universities: [],
  exceptions: 'كلية الطب',
  notes: null,
  activatedBy: 'محمد',
  activatedAt: '2026-12-15T09:00:00Z',
  applications: 3,
}

const draft: AgreementView = { ...active, id: 'v2', version: 2, status: 'Draft', effectiveFrom: '2027-09-01', activatedBy: null, activatedAt: null, applications: 0 }

const partner: PartnerDetail = {
  id: 'pa1',
  name: 'Bahçeşehir University',
  kind: 'University',
  university: { id: 'u1', name: 'Bahçeşehir University' },
  country: 'Turkey',
  contact: null,
  notes: null,
  versions: [active],
}

const rows: PartnerRow[] = [
  { id: 'pa1', name: 'Bahçeşehir University', kind: 'University', country: 'Turkey', activeVersion: 1, activeSince: '2027-01-01', hasDraft: false, universities: 1 },
  { id: 'pa2', name: 'شركة النور', kind: 'Company', country: 'Turkey', activeVersion: null, activeSince: null, hasDraft: true, universities: 0 },
]

function body(init?: RequestInit) {
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function partnerRoutes(calls: Call[], current: { detail: PartnerDetail }): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/partners') && !url.includes('/api/agreements')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/calculate?fee=10000')) return json({ commission: { amount: 1350, currency: 'USD' } })
      if (url.includes('/api/partners/faculties')) return json(['Engineering', 'Medicine'])
      if (url.endsWith('/api/partners') && method === 'GET') return json(rows)
      if (url.endsWith('/api/partners') && method === 'POST') return json(partner, 201)
      if (url.endsWith('/api/partners/pa1/agreements')) {
        current.detail = { ...partner, versions: [draft, active] }
        return json(current.detail, 201)
      }
      if (url.endsWith('/api/agreements/v2') && method === 'PUT') return json(current.detail)
      if (url.endsWith('/api/agreements/v2/activate')) {
        current.detail = { ...partner, versions: [{ ...draft, status: 'Active' }, { ...active, status: 'Ended', endsOn: '2027-08-31' }] }
        return json(current.detail)
      }
      if (url.endsWith('/api/partners/pa1')) return json(current.detail)
      return undefined
    },
    (url) => (url.endsWith('/api/universities') ? json([{ id: 'u1', name: 'Bahçeşehir University', country: 'Turkey', city: null, students: 0 }]) : undefined),
  ]
}

const application: ApplicationDetail = {
  application: {
    id: 'p1',
    code: 'EVER-000001',
    student: { id: 's1', name: 'عمر الشامي' },
    studentCode: 'STU-000001',
    university: { id: 'u1', name: 'Bahçeşehir University' },
    program: { id: 'g1', name: 'Computer Engineering' },
    faculty: 'Engineering',
    degree: 'Bachelor',
    language: 'English',
    intakeYear: 2027,
    intakeTerm: 'Fall',
    fee: { amount: 10000, currency: 'USD' },
    stage: 'PaymentUnderReview',
    stageChangedAt: '2026-12-10T09:00:00Z',
    stageNote: null,
    visaStatus: 'NotStarted',
    offerExpiresOn: null,
    agent: null,
    createdAt: '2026-12-10T09:00:00Z',
  },
  history: [],
  files: [],
  enrollmentId: null,
  visaNote: null,
  cancelReason: null,
  nextStages: [],
  canEdit: false,
  canCancel: false,
  canProcess: false,
  route: {
    partnerId: 'pa2',
    partnerName: 'شركة النور',
    kind: 'Company',
    agreementId: 'c1',
    version: 1,
    status: 'Active',
    note: null,
    setAt: '2026-12-11T09:00:00Z',
    expectedCommission: { amount: 1000, currency: 'USD' },
  },
  canChooseRoute: true,
  routeNeedsReason: true,
}

const options: RouteOption[] = [
  { agreementId: 'c1', partnerId: 'pa2', partnerName: 'شركة النور', kind: 'Company', version: 1, expectedCommission: { amount: 1000, currency: 'USD' }, fits: true, exclusive: false },
  { agreementId: 'v1', partnerId: 'pa1', partnerName: 'Bahçeşehir University', kind: 'University', version: 1, expectedCommission: { amount: 1350, currency: 'USD' }, fits: true, exclusive: false },
]

function applicationRoutes(calls: Call[], detail = application, choices = options): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/applications/p1')) return undefined
      if (url.endsWith('/disputes')) return json([])
      calls.push({ url, method, body: body(init) })
      if (url.endsWith('/routes')) return json(choices)
      if (url.endsWith('/route') && method === 'PUT') {
        const chosen = choices.find((o) => o.agreementId === body(init).agreementId)!
        return json({ ...detail, route: { ...application.route!, ...chosen, note: body(init).note } })
      }
      return json(detail)
    },
  ]
}

describe('partners and agreements', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists partners with the version in force and adds a university', { timeout: 15000 }, async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: partnerRoutes(calls, { detail: partner }) })
    await renderApp('/partners')
    expect(await screen.findByText(/^الإصدار 1 منذ/, {}, slow)).toBeInTheDocument()
    expect(screen.getByText('لا يوجد إصدار ساري')).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'أضف جهة' })))
    const dialog = screen.getByRole('dialog')
    await waitFor(() => expect(within(dialog).getAllByRole('option')).toHaveLength(2))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('الجامعة'), { target: { value: 'u1' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/api/partners'))).toBe(true))
    expect(calls.find((c) => c.method === 'POST')!.body).toMatchObject({ kind: 'University', universityId: 'u1' })
    expect(await screen.findByRole('heading', { name: 'Bahçeşehir University', level: 1 }, slow)).toBeInTheDocument()
  })

  it('shows the terms in force with a worked example, then writes a new version and puts it in force', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: partnerRoutes(calls, { detail: partner }) })
    await renderApp('/partners/pa1')
    const v1 = await screen.findByRole('region', { name: 'الإصدار 1' }, slow)
    expect(within(v1).getByText('إثبات الدفع · التثبيت')).toBeInTheDocument()
    expect(within(v1).getByText(/خصم مبكر/)).toBeInTheDocument()

    await act(async () => fireEvent.change(within(v1).getByLabelText(/مثال/), { target: { value: '10000' } }))
    expect(await within(v1).findByText(/عمولة إيفرست/, {}, slow)).toHaveTextContent('1,350')

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'إصدار جديد' })))
    await act(async () => fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'حفظ' })))
    const v2 = await screen.findByRole('region', { name: 'الإصدار 2' }, slow)
    expect(within(v2).getByText('مسودة')).toBeInTheDocument()

    await act(async () => fireEvent.change(within(v2).getByLabelText('النسبة %'), { target: { value: '18' } }))
    await act(async () => fireEvent.click(within(v2).getByRole('button', { name: 'اعتمد واجعلها سارية' })))
    await waitFor(() => expect(calls.some((c) => c.url.endsWith('/agreements/v2/activate'))).toBe(true))
    expect(calls.find((c) => c.method === 'PUT')!.body).toMatchObject({ rate: 18, conditions: ['PaymentProof', 'EnrollmentConfirmed'] })
    expect(await screen.findByText('منتهي', {}, slow)).toBeInTheDocument()
  })

  it('saves a draft with gaps but marks what is missing before putting it in force', async () => {
    const calls: Call[] = []
    const company: PartnerDetail = {
      ...partner,
      kind: 'Company',
      university: null,
      versions: [{ ...draft, effectiveFrom: '2026-12-01', discounts: [{ label: 'خصم', kind: 'Percent', value: 10 }] }, active],
    }
    mockApi({ signedIn: admin, routes: partnerRoutes(calls, { detail: company }) })
    await renderApp('/partners/pa1')
    const v2 = await screen.findByRole('region', { name: 'الإصدار 2' }, slow)
    const click = (name: string) => act(async () => fireEvent.click(within(v2).getByRole('button', { name })))
    const covered = await within(v2).findByRole('checkbox', { name: 'Bahçeşehir University' })
    const rate = within(v2).getByRole('textbox', { name: 'النسبة %' })
    const discount = within(v2).getByRole('textbox', { name: 'القيمة' })
    await act(async () => fireEvent.change(rate, { target: { value: '180' } }))
    await act(async () => fireEvent.change(discount, { target: { value: 'عشرة' } }))

    await click('اعتمد واجعلها سارية')
    expect(rate).toHaveAccessibleDescription('أكبر رقم مسموح 100.')
    expect(discount).toHaveAccessibleDescription(/أكبر من صفر/)
    expect(within(v2).getByLabelText('يبدأ من', { exact: false })).toHaveAccessibleDescription('لازم يبدأ بعد الإصدارات اللي قبله.')
    expect(covered).toHaveAccessibleDescription('اختار الجامعات اللي بتشملها اتفاقية الشركة.')
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)

    // A draft can wait for the rest.
    await act(async () => fireEvent.change(rate, { target: { value: '18' } }))
    await act(async () => fireEvent.change(discount, { target: { value: '12.5' } }))
    await click('احفظ المسودة')
    expect(await within(v2).findByRole('status')).toHaveTextContent('انحفظت المسودة.')
    expect(calls.find((c) => c.method === 'PUT')!.body).toMatchObject({ rate: 18, discounts: [{ label: 'خصم', kind: 'Percent', value: 12.5 }] })
    expect(calls.some((c) => c.url.endsWith('/activate'))).toBe(false)
  })

  it('the CEO moves a paid application to another route only with a reason', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: applicationRoutes(calls) })
    await renderApp('/applications/p1')
    expect(await screen.findByText('شركة النور', {}, slow)).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تعديل' })))
    const dialog = screen.getByRole('dialog')
    const university = await within(dialog).findByRole('radio', { name: /Bahçeşehir University/ }, slow)
    await act(async () => fireEvent.click(university))
    expect(within(dialog).getByText(/الطالب دفع: تغيير المسار/)).toBeInTheDocument()

    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const reason = within(dialog).getByRole('textbox', { name: 'سبب الاستثناء' })
    expect(reason).toBeInvalid()
    expect(within(dialog).getByRole('alert')).toHaveTextContent('سبب الاستثناء')
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)

    await act(async () => fireEvent.change(reason, { target: { value: 'طلب الجامعة' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ agreementId: 'v1', note: 'طلب الجامعة' }))
  })

  it('after payment a route withdrawn with the university is chosen again only with a reason', async () => {
    const calls: Call[] = []
    const withdrawn: ApplicationDetail = { ...application, route: null }
    mockApi({ signedIn: admin, routes: applicationRoutes(calls, withdrawn) })
    await renderApp('/applications/p1')

    const choose = await screen.findByRole('button', { name: 'اختر المسار' }, slow)
    await act(async () => fireEvent.click(choose))
    const dialog = screen.getByRole('dialog')
    const university = await within(dialog).findByRole('radio', { name: /Bahçeşehir University/ }, slow)
    await act(async () => fireEvent.click(university))
    expect(within(dialog).getByText(/الطالب دفع: تغيير المسار/)).toBeInTheDocument()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('textbox', { name: 'سبب الاستثناء' })).toBeInvalid()
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
  })

  it('writes the commission by nationality, degree and faculty, in order', { timeout: 15000 }, async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: partnerRoutes(calls, { detail: { ...partner, versions: [draft, active] } }) })
    await renderApp('/partners/pa1')
    const v2 = await screen.findByRole('region', { name: 'الإصدار 2' }, slow)
    await act(async () => fireEvent.click(within(v2).getByRole('radio', { name: /حسب الطالب/ })))
    await act(async () => fireEvent.click(within(v2).getByRole('button', { name: /أضف قاعدة/ })))
    const [one, two] = [1, 2].map((n) => within(v2).getByRole('group', { name: `القاعدة ${n}` }))
    await within(one).findByRole('option', { name: 'Medicine' })
    // A university's own agreement is about that one university: its rules tell no universities apart.
    expect(within(one).queryByLabelText('الجامعة')).not.toBeInTheDocument()
    const pick = (group: HTMLElement, label: string, value: string) =>
      act(async () => fireEvent.change(within(group).getByLabelText(label), { target: { value } }))
    await pick(one, 'النسبة %', '10')
    await pick(two, 'النسبة %', '30')
    await pick(two, 'الجنسية (بلد الجواز)', 'SY')
    await pick(two, 'الجنسية (بلد الجواز)', 'IQ')
    await pick(two, 'الدرجة', 'Master')
    await pick(two, 'الكلية', 'Medicine')
    await act(async () => fireEvent.click(within(two).getByRole('button', { name: /شيل العراق/ })))
    // The general rule must come last, or it takes everyone.
    await act(async () => fireEvent.click(within(two).getByRole('button', { name: 'قدّمها بالترتيب' })))
    await act(async () => fireEvent.click(within(v2).getByRole('checkbox', { name: /ما بينقدّموا إلا عن طريق/ })))
    await act(async () => fireEvent.click(within(v2).getByRole('button', { name: 'احفظ المسودة' })))
    await waitFor(() => expect(calls.some((c) => c.method === 'PUT')).toBe(true))
    const any = { nationalities: [], degrees: [], faculties: [], languages: [], terms: [], rateKind: 'Percent' }
    expect(calls.find((c) => c.method === 'PUT')!.body).toMatchObject({
      rate: 0,
      exclusive: true,
      rules: [
        { ...any, nationalities: ['SY'], degrees: ['Master'], faculties: ['Medicine'], rate: 30 },
        { ...any, rate: 10 },
      ],
    })
  })

  it("lets a company's rule be about some of its universities, and never one it stopped covering", { timeout: 15000 }, async () => {
    const calls: Call[] = []
    const covered = [
      { id: 'u1', name: 'Bahçeşehir University' },
      { id: 'u2', name: 'Medipol University' },
    ]
    const any = { nationalities: [], degrees: [], faculties: [], languages: [], terms: [], rateKind: 'Percent' as const }
    const byUniversity = { rate: 0, universities: covered, rules: [{ ...any, rate: 20, universities: ['u1'] }, { ...any, rate: 10 }] }
    const company: PartnerDetail = {
      ...partner,
      name: 'شركة النور',
      kind: 'Company',
      university: null,
      versions: [{ ...draft, ...byUniversity }, { ...active, ...byUniversity }],
    }
    const catalog: Route = (url) =>
      url.endsWith('/api/universities')
        ? json([...covered, { id: 'u3', name: 'Özyeğin University' }].map((u) => ({ ...u, country: 'Turkey', city: null, students: 0 })))
        : undefined
    mockApi({ signedIn: admin, routes: [catalog, ...partnerRoutes(calls, { detail: company })] })
    await renderApp('/partners/pa1')

    // The version in force says which university each rule is for.
    const v1 = await screen.findByRole('region', { name: 'الإصدار 1' }, slow)
    expect(v1).toHaveTextContent(/1\. Bahçeşehir University: 20%/)
    expect(v1).toHaveTextContent(/2\. كل الطلاب: 10%/)

    const v2 = screen.getByRole('region', { name: 'الإصدار 2' })
    const [one, two] = [1, 2].map((n) => within(v2).getByRole('group', { name: `القاعدة ${n}` }))
    // A rule is picked from the universities the version covers, not from the whole catalog.
    await within(two).findByRole('option', { name: 'Medipol University' })
    expect(within(one).getByRole('button', { name: 'شيل Bahçeşehir University' })).toBeInTheDocument()
    expect(within(two).queryByRole('option', { name: 'Özyeğin University' })).not.toBeInTheDocument()
    await act(async () => fireEvent.change(within(two).getByLabelText('الجامعة'), { target: { value: 'u2' } }))
    expect(within(two).getByRole('button', { name: 'شيل Medipol University' })).toBeInTheDocument()

    // No longer covered, no longer in any rule.
    await act(async () => fireEvent.click(within(v2).getByRole('checkbox', { name: 'Medipol University' })))
    expect(within(v2).queryByRole('button', { name: 'شيل Medipol University' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(within(v2).getByRole('button', { name: 'احفظ المسودة' })))
    await waitFor(() => expect(calls.some((c) => c.method === 'PUT')).toBe(true))
    expect(calls.find((c) => c.method === 'PUT')!.body).toMatchObject({
      universityIds: ['u1'],
      rules: [
        { ...any, rate: 20, universities: ['u1'] },
        { ...any, rate: 10, universities: [] },
      ],
    })
  })

  it('going around a partner with exclusivity needs its reason', async () => {
    const calls: Call[] = []
    const choices = [{ ...options[0], fits: false, expectedCommission: null }, { ...options[1], exclusive: true }]
    const unpaid: ApplicationDetail = {
      ...application,
      route: null,
      routeNeedsReason: false,
      application: { ...application.application, stage: 'Submitted' },
    }
    mockApi({ signedIn: admin, routes: applicationRoutes(calls, unpaid, choices) })
    await renderApp('/applications/p1')
    const choose = await screen.findByRole('button', { name: 'اختر المسار' }, slow)
    await act(async () => fireEvent.click(choose))
    const dialog = screen.getByRole('dialog')
    const company = await within(dialog).findByRole('radio', { name: /شركة النور.*العمولة يدوي/ }, slow)
    await act(async () => fireEvent.click(company))
    expect(within(dialog).getByText(/Bahçeşehir University عندها حصرية/)).toBeInTheDocument()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(within(dialog).getByRole('textbox')).toBeInvalid()
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)

    await act(async () => fireEvent.click(within(dialog).getByRole('radio', { name: /Bahçeşehir University/ })))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toMatchObject({ agreementId: 'v1' }))
  })

  it('is in the menu only for whoever sees agreements', async () => {
    mockApi({ signedIn: admin, routes: partnerRoutes([], { detail: partner }) })
    const { unmount } = await renderApp('/')
    expect(await screen.findByRole('link', { name: 'الجهات والاتفاقيات' }, slow)).toBeInTheDocument()
    unmount()
    vi.unstubAllGlobals()

    mockApi({ signedIn: staff, routes: [] })
    await renderApp('/')
    await waitFor(() => expect(screen.getByRole('link', { name: 'الرئيسية' })).toBeInTheDocument(), slow)
    expect(screen.queryByRole('link', { name: 'الجهات والاتفاقيات' })).not.toBeInTheDocument()
  })
})
