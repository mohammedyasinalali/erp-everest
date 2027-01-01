import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { addMonths, buildPlan } from '../../students/api'
import type { StudentProfile } from '../../students/types'
import type { CurrentUser } from '../../auth/types'
import { json, mockApi, renderApp, staff, type Route } from '../../test/utils'

/** The admissions officer's real permissions: they run the installment plan but don't change a registration. */
const officer: CurrentUser = { ...staff, permissions: ['admissions.process', 'enrollments.manage', 'students.edit'] }

type Call = { url: string; method: string; body: unknown }

const summary = { total: 12, direct: 2, withMissingReceipts: 3, receiptsToReview: 4 }

const list = [
  {
    id: 's1',
    code: 'STU-000001',
    fullName: 'عمر الشامي',
    nationality: 'سوريا',
    phone: null,
    agent: { id: 'a1', name: 'أحمد العلي' },
    universities: ['Bahçeşehir University'],
    installments: 2,
    missingReceipts: 0,
    pendingReview: 1,
    nextDueOn: '2026-12-05',
    missingPapers: 2,
  },
  {
    id: 's2',
    code: 'STU-000002',
    fullName: 'لانا خوري',
    nationality: 'سوريا',
    phone: null,
    agent: null,
    universities: ['Istanbul Medipol University'],
    installments: 3,
    missingReceipts: 1,
    pendingReview: 0,
    nextDueOn: '2026-11-15',
    missingPapers: 0,
  },
]

const receipt = {
  id: 'r1',
  paidOn: '2026-11-14',
  amountPaid: { amount: 2100, currency: 'USD' },
  submittedAt: '2026-11-14T10:00:00Z',
  status: 'Pending',
  rejectionReason: null,
  reviewedAt: null,
  file: { id: 'f1', fileName: 'decont.pdf', contentType: 'application/pdf', sizeBytes: 100 },
}

const omar: StudentProfile = {
  id: 's1',
  fullName: 'عمر الشامي',
  firstName: 'عمر',
  lastName: 'الشامي',
  nationality: 'سوريا',
  passportNumber: 'N123',
  phone: '+90 500',
  email: null,
  agent: { id: 'a1', name: 'أحمد العلي' },
  createdAt: '2026-11-01T10:00:00Z',
  code: 'STU-000001',
  passportCountry: 'SY',
  birthDate: null,
  files: [],
  applications: [],
  canChangePassport: true,
  canEdit: true,
  canMoveAgent: true,
  canSetCommission: true,
  canOpenAgent: true,
  applicant: { degree: null, gender: null, fatherName: null, motherName: null },
  enrollments: [
    {
      id: 'e1',
      university: { id: 'u1', name: 'Bahçeşehir University' },
      program: 'هندسة الحاسوب',
      enrolledOn: '2026-11-02',
      commission: { amount: { amount: 450, currency: 'USD' }, status: 'Due', paidOn: null, agent: { id: 'a1', name: 'أحمد العلي' } },
      installments: [
        { id: 'i1', number: 1, amount: { amount: 2100, currency: 'USD' }, dueOn: '2026-11-05', status: 'PendingReview', daysOverdue: 0, latestReceipt: receipt as never, canEdit: false, canDelete: false },
        { id: 'i2', number: 2, amount: { amount: 2100, currency: 'USD' }, dueOn: '2026-12-05', status: 'Upcoming', daysOverdue: 0, latestReceipt: null, canEdit: true, canDelete: true },
      ],
      total: [{ amount: 4200, currency: 'USD' }],
      paid: [],
      canDelete: false,
      canSetCommission: true,
      shareAgent: { id: 'a1', name: 'أحمد العلي' },
    },
  ],
}

function routes(calls: Call[], profile: StudentProfile = omar): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      const body = init?.body instanceof FormData ? Object.fromEntries(init.body) : init?.body ? JSON.parse(String(init.body)) : undefined
      calls.push({ url, method, body })
      if (url === '/api/students' && method === 'POST') return json({ ...omar, id: 's9', enrollments: [] }, 201)
      if (url === '/api/universities' && method === 'POST') return json({ id: 'u9', name: body.name, country: body.country, city: null, students: 0 }, 201)
      if (method === 'DELETE' && url.startsWith('/api/students/')) return new Response(null, { status: 204 })
      return json(profile.enrollments[0] ?? {}, method === 'POST' ? 201 : 200)
    },
    (url) => (url.endsWith('/api/students/summary') ? json(summary) : undefined),
    (url) => (url.includes('/api/students?') ? json(list) : undefined),
    (url) => (url.endsWith(`/api/students/${profile.id}`) ? json(profile) : undefined),
    (url) => (url.includes('/api/agents?') ? json([{ id: 'a1', fullName: 'أحمد العلي', status: 'Active' }]) : undefined),
    (url) =>
      url.endsWith('/api/universities')
        ? json([{ id: 'u1', name: 'Bahçeşehir University', country: 'Turkey', city: 'Istanbul', students: 3 }])
        : undefined,
  ]
}

describe('Students list', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the summary, agent or direct, and the installment state', async () => {
    mockApi({ signedIn: officer, routes: routes([]) })
    await renderApp('/students')

    expect(await screen.findByText('عمر الشامي')).toBeInTheDocument()
    expect(screen.getByText('12')).toBeInTheDocument()
    expect(screen.getByText('اتنين إجوا مباشرة')).toBeInTheDocument()
    const lana = screen.getByText('لانا خوري').closest('tr')!
    expect(within(lana).getByText('مباشر (بلا وكيل)')).toBeInTheDocument()
    expect(within(lana).getByText('1 ناقص')).toBeInTheDocument()
    expect(within(lana).queryByText(/ناقص ورق/)).not.toBeInTheDocument()
    expect(screen.getByText('ناقص ورقتين')).toBeInTheDocument()
    expect(within(screen.getByText('عمر الشامي').closest('tr')!).getByText('1 للمراجعة')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'الطلاب' })).toBeInTheDocument()
    // The officer records payments, so the receipts waiting are theirs to review.
    expect(screen.getByText('ديكونتات للمراجعة')).toBeInTheDocument()
  })

  it("doesn't count receipts to review for someone who doesn't review them", async () => {
    mockApi({ signedIn: { ...staff, position: 'Marketing' }, routes: routes([]) })
    await renderApp('/students')

    expect(await screen.findByText('عمر الشامي')).toBeInTheDocument()
    expect(screen.getByText('12')).toBeInTheDocument()
    expect(screen.queryByText('ديكونتات للمراجعة')).not.toBeInTheDocument()
  })

  it('adds a student from the registration page', async () => {
    mockApi({ signedIn: officer, routes: routes([]) })
    await renderApp('/students')
    expect(await screen.findByRole('link', { name: '+ إضافة طالب' })).toHaveAttribute('href', '/students/new')
  })

  it('offers adding a student to sales too, and to nobody else', async () => {
    mockApi({ signedIn: { ...staff, position: 'SalesConsultant', permissions: ['leads.manage'] }, routes: routes([]) })
    const sales = await renderApp('/students')
    expect(await screen.findByRole('link', { name: '+ إضافة طالب' })).toBeInTheDocument()
    sales.unmount()

    mockApi({ signedIn: { ...staff, position: 'FinanceOfficer', permissions: ['enrollments.manage'] }, routes: routes([]) })
    const { router } = await renderApp('/students')
    expect(await screen.findByText('عمر الشامي')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: '+ إضافة طالب' })).not.toBeInTheDocument()
    // Typing the address lands back on the list.
    await act(async () => void router.navigate('/students/new'))
    await waitFor(() => expect(router.state.location.pathname).toBe('/students'))
  })
})

describe('Student profile', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows the enrollment, its installments and the commission', async () => {
    mockApi({ signedIn: officer, routes: routes([]) })
    await renderApp('/students/s1')

    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    expect(within(card).getByText(/هندسة الحاسوب/)).toBeInTheDocument()
    expect(within(card).getByText('$450')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'أحمد العلي' })).toHaveAttribute('href', '/agents/a1')
    const rows = within(card).getAllByRole('row')
    // The paid-for-review row can be confirmed but not edited; the upcoming one can be paid, edited or deleted.
    expect(within(rows[1]).getByRole('button', { name: 'تأكيد' })).toBeInTheDocument()
    expect(within(rows[1]).queryByRole('button', { name: 'تسجيل دفعة' })).not.toBeInTheDocument()
    expect(within(rows[2]).getByRole('button', { name: 'تسجيل دفعة' })).toBeInTheDocument()
    expect(within(rows[2]).getByRole('button', { name: 'حذف القسط 2' })).toBeInTheDocument()
    // Has an enrollment, so the student itself can't be deleted.
    expect(screen.queryByRole('button', { name: 'حذف' })).not.toBeInTheDocument()
  })

  it('confirms an agent receipt from the student page', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: officer, routes: routes(calls) })
    await renderApp('/students/s1')
    const confirm = await screen.findByRole('button', { name: 'تأكيد' })
    await act(async () => fireEvent.click(confirm))
    expect(calls[0]).toMatchObject({ url: '/api/receipts/r1/confirm', method: 'POST' })
  })

  it('leaves the file and the receipts alone for someone who only sees the student', async () => {
    const seen: StudentProfile = { ...omar, canEdit: false, canMoveAgent: false }
    mockApi({ signedIn: { ...staff, position: 'Marketing' }, routes: routes([], seen) })
    await renderApp('/students/s1')

    const info = (await screen.findByRole('heading', { name: 'معلومات الطالب' })).closest('section')!
    expect(within(info).getByText('N123')).toBeInTheDocument()
    expect(within(info).queryByRole('button')).not.toBeInTheDocument()
    // The degree isn't known yet, so registering would start at the details they can't change.
    expect(screen.queryByRole('link', { name: '+ طلب جديد' })).not.toBeInTheDocument()

    // The receipt opens for them; deciding on it is for those who record payments.
    const card = screen.getByRole('heading', { name: 'Bahçeşehir University' }).closest('section')!
    const pending = within(card).getAllByRole('row')[1]
    expect(within(pending).getByRole('link', { name: 'عرض' })).toBeInTheDocument()
    expect(within(pending).queryByRole('button')).not.toBeInTheDocument()
  })

  it('adds no papers and starts no application from an account kept for a handover, unless that was named', async () => {
    const leaving: CurrentUser = { ...staff, handoverUntil: '2026-12-31T20:59:59Z' }
    const known: StudentProfile = { ...omar, canEdit: false, canMoveAgent: false, applicant: { ...omar.applicant, degree: 'Bachelor' } }
    mockApi({ signedIn: leaving, routes: routes([], known) })
    const view = await renderApp('/students/s1')

    const papers = (await screen.findByRole('heading', { name: 'أوراق الطالب' })).closest('section')!
    expect(screen.getByText(/حسابك بفترة تسليم لحد/)).toBeInTheDocument()
    expect(within(papers).queryByLabelText(/^ارفع /)).not.toBeInTheDocument()
    expect(screen.queryByText('أضف صورة')).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: '+ طلب جديد' })).not.toBeInTheDocument()
    view.unmount()

    // Students' files were named for the handover: the papers and the applications go on.
    mockApi({ signedIn: { ...leaving, permissions: ['students.edit'] }, routes: routes([], known) })
    await renderApp('/students/s1')
    const again = (await screen.findByRole('heading', { name: 'أوراق الطالب' })).closest('section')!
    expect(within(again).getAllByLabelText(/^ارفع /).length).toBeGreaterThan(0)
    expect(screen.getByText('أضف صورة')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: '+ طلب جديد' })).toBeInTheDocument()
  })

  it('keeps the agent as it is once the student has applied', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: officer, routes: routes(calls, { ...omar, passportNumber: 'N1234567', canMoveAgent: false }) })
    await renderApp('/students/s1')

    const info = (await screen.findByRole('heading', { name: 'معلومات الطالب' })).closest('section')!
    await act(async () => fireEvent.click(within(info).getByRole('button', { name: 'تعديل المعلومات' })))
    const dialog = screen.getByRole('dialog', { name: 'تعديل الطالب' })
    expect(within(dialog).queryByRole('combobox', { name: 'الوكيل' })).not.toBeInTheDocument()
    expect(within(dialog).getByText('أحمد العلي')).toBeInTheDocument()
    expect(within(dialog).getByText(/بيقرره النائب أو المدير التنفيذي/)).toBeInTheDocument()

    // The rest of the file is still corrected, and the agent goes back as it was.
    fireEvent.change(within(dialog).getByLabelText('رقم الهاتف'), { target: { value: '+90 555' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls[0]).toMatchObject({ url: '/api/students/s1', method: 'PUT', body: { phone: '+90 555', agentId: 'a1' } })
  })

  it('gives the student to another employee and shows who had them', async () => {
    const calls: Call[] = []
    const people: Route = (url) =>
      url.endsWith('/agents/owners') ? json([{ id: 'u1', name: 'رنا', position: 'SalesConsultant' }, { id: 'u2', name: 'ليلى', position: 'Hospitality' }]) : undefined
    const assigned: StudentProfile = {
      ...omar,
      responsible: { id: 'u1', name: 'رنا' },
      responsibles: [
        { employee: { id: 'u1', name: 'رنا' }, startedAt: '2026-12-02T10:00:00Z', endedAt: null, setBy: 'محمد' },
        { employee: { id: 'u3', name: 'هبة' }, startedAt: '2026-11-01T10:00:00Z', endedAt: '2026-12-02T10:00:00Z', setBy: null },
      ],
      canAssign: true,
      canOpenAgent: true,
    }
    mockApi({ signedIn: officer, routes: [people, ...routes(calls, assigned)] })
    const view = await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'الموظف المسؤول' })).closest('section')!
    expect(within(card).getByText('هبة')).toBeInTheDocument()
    expect(within(card).getByText(/حدده محمد/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'أحمد العلي' })).toHaveAttribute('href', '/agents/a1')

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'تغيير' })))
    const dialog = screen.getByRole('dialog')
    await within(dialog).findByRole('option', { name: /ليلى/ })
    expect(within(dialog).queryByRole('option', { name: /رنا/ })).not.toBeInTheDocument()
    fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: 'u2' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls).toEqual([{ url: '/api/students/s1/responsible', method: 'PUT', body: { userId: 'u2' } }])
    view.unmount()

    // Someone who only has this student: no way to pass them on, and no link to an agent they can't open.
    mockApi({ signedIn: staff, routes: routes([], { ...assigned, canAssign: false, canOpenAgent: false }) })
    await renderApp('/students/s1')
    const theirs = (await screen.findByRole('heading', { name: 'الموظف المسؤول' })).closest('section')!
    expect(within(theirs).queryByRole('button')).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'أحمد العلي' })).not.toBeInTheDocument()
  })

  it('records a payment with its receipt', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: officer, routes: routes(calls) })
    await renderApp('/students/s1')
    const record = await screen.findByRole('button', { name: 'تسجيل دفعة' })
    await act(async () => fireEvent.click(record))
    const dialog = screen.getByRole('dialog', { name: 'تسجيل دفعة' })
    const file = new File(['%PDF'], 'decont.pdf', { type: 'application/pdf' })
    fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [file] } })
    fireEvent.change(within(dialog).getByLabelText('تاريخ الدفع بالبنك'), { target: { value: '2026-11-10' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ الدفعة' })))

    expect(calls[0].url).toBe('/api/installments/i2/payment')
    expect(calls[0].body).toMatchObject({ paidOn: '2026-11-10', amount: '2100', currency: 'USD' })
  })

  it('refreshes the menu badges after a payment is recorded', async () => {
    const fetchMock = mockApi({ signedIn: officer, routes: routes([]) })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    const navCalls = () => fetchMock.mock.calls.filter(([u]) => String(u).endsWith('/api/nav/counts')).length
    await waitFor(() => expect(navCalls()).toBeGreaterThan(0))
    const before = navCalls()

    const rows = within(card).getAllByRole('row')
    await act(async () => fireEvent.click(within(rows[2]).getByRole('button', { name: 'تسجيل دفعة' })))
    const dialog = screen.getByRole('dialog')
    fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [new File(['%PDF'], 'd.pdf', { type: 'application/pdf' })] } })
    fireEvent.change(within(dialog).getByLabelText('تاريخ الدفع بالبنك'), { target: { value: '2026-11-10' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ الدفعة' })))
    await waitFor(() => expect(navCalls()).toBeGreaterThan(before))
  })

  it("shows the agent's share to someone who may not enter it without a way to change it", async () => {
    const notTheirs: StudentProfile = {
      ...omar,
      canSetCommission: false,
      enrollments: omar.enrollments.map((e) => ({ ...e, canSetCommission: false })),
    }
    mockApi({ signedIn: officer, routes: [(url, method) => (method === 'GET' && url === '/api/students/s1' ? json(notTheirs) : undefined), ...routes([])] })
    await renderApp('/students/s1')

    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    expect(within(card).getByText('$450')).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'تعديل' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ تسجيل قديم' })))
    expect(within(screen.getByRole('dialog', { name: 'تسجيل قديم بجامعة' })).queryByLabelText('عمولة أحمد العلي')).not.toBeInTheDocument()
  })

  it('enrolls at a new university with a generated plan', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: officer, routes: routes(calls) })
    await renderApp('/students/s1')
    const enroll = await screen.findByRole('button', { name: '+ تسجيل قديم' })
    await act(async () => fireEvent.click(enroll))
    const dialog = screen.getByRole('dialog', { name: 'تسجيل قديم بجامعة' })

    await within(dialog).findByRole('option', { name: 'Bahçeşehir University' })
    fireEvent.change(within(dialog).getByLabelText('الجامعة'), { target: { value: '__new__' } })
    fireEvent.change(within(dialog).getByLabelText('الجامعة', { selector: 'input' }), { target: { value: 'Özyeğin University' } })
    fireEvent.change(within(dialog).getByLabelText('البلد'), { target: { value: 'تركيا' } })
    fireEvent.change(within(dialog).getByLabelText('تاريخ التسجيل'), { target: { value: '2026-09-01' } })
    fireEvent.change(within(dialog).getByLabelText('عدد الأقساط'), { target: { value: '3' } })
    fireEvent.change(within(dialog).getByLabelText('كل'), { target: { value: '4' } })
    fireEvent.change(within(dialog).getByLabelText('قيمة كل قسط'), { target: { value: '1500' } })
    fireEvent.change(within(dialog).getByLabelText('تاريخ أول قسط'), { target: { value: '2026-09-15' } })
    fireEvent.change(within(dialog).getByLabelText('عمولة أحمد العلي'), { target: { value: '400' } })
    expect(within(dialog).getByText(/المجموع \u2066\$4,500\u2069/)).toBeInTheDocument()
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    expect(calls[0]).toEqual({ url: '/api/universities', method: 'POST', body: { name: 'Özyeğin University', country: 'تركيا', city: null } })
    expect(calls[1]).toEqual({
      url: '/api/students/s1/enrollments',
      method: 'POST',
      body: {
        universityId: 'u9',
        program: null,
        enrolledOn: '2026-09-01',
        installments: [
          { amount: 1500, currency: 'USD', dueOn: '2026-09-15' },
          { amount: 1500, currency: 'USD', dueOn: '2027-01-15' },
          { amount: 1500, currency: 'USD', dueOn: '2027-05-15' },
        ],
        commission: { amount: 400, currency: 'USD' },
      },
    })
  })

  it('says the commission is locked only when the API says so', async () => {
    let answer = json({ title: 'x' }, 500)
    const commission: Route = (url, method) => (method === 'PUT' && url.endsWith('/commission') ? answer : undefined)
    mockApi({ signedIn: officer, routes: [commission, ...routes([])] })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    const edit = within(card).getAllByRole('button', { name: 'تعديل' }).find((b) => b.classList.contains('link-btn'))!
    await act(async () => fireEvent.click(edit))
    const dialog = screen.getByRole('dialog', { name: 'عمولة الوكيل' })
    const save = within(dialog).getByRole('button', { name: 'حفظ' })

    await act(async () => fireEvent.click(save))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('ما زبط الحفظ')

    answer = json({ title: 'x', errors: { amount: ['The commission was just paid or changed.'] } }, 400)
    await act(async () => fireEvent.click(save))
    await waitFor(() => expect(within(dialog).getByRole('alert')).toHaveTextContent('العمولة اندفعت أو تغيّرت هلأ'))
  })

  it('corrects only the date of a registration that came from an application', async () => {
    const applied: StudentProfile = { ...omar, enrollments: [{ ...omar.enrollments[0], fromApplication: true }] }
    mockApi({ signedIn: { ...staff, permissions: ['applications.edit_registered'] }, routes: routes([], applied) })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    const edit = within(card).getAllByRole('button', { name: 'تعديل' }).find((b) => !b.classList.contains('link-btn'))!
    await act(async () => fireEvent.click(edit))

    const dialog = screen.getByRole('dialog', { name: 'تعديل التسجيل' })
    expect(within(dialog).getByText(/الجامعة والاختصاص بيتغيروا من الطلب/)).toBeInTheDocument()
    expect(within(dialog).getByLabelText('الجامعة')).toBeDisabled()
    expect(within(dialog).getByLabelText('الاختصاص (اختياري)')).toBeDisabled()
    expect(within(dialog).getByLabelText('تاريخ التسجيل')).toBeEnabled()
  })

  it("starts the share from the agent's table and asks why when it isn't that", async () => {
    const calls: Call[] = []
    const agreed = { kind: 'PercentOfEverest' as const, rate: 40, amount: { amount: 600, currency: 'USD' as const }, unknown: null }
    const withTable: StudentProfile = { ...omar, enrollments: [{ ...omar.enrollments[0], commission: null, agreed }] }
    mockApi({ signedIn: officer, routes: routes(calls, withTable) })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'حطّ عمولة' })))
    const dialog = within(screen.getByRole('dialog', { name: 'عمولة الوكيل' }))

    // The table's amount is offered, and taking it needs no reason.
    expect(dialog.getByLabelText('العمولة')).toHaveValue(600)
    expect(dialog.getByText(/بحسب جدول الوكيل: \$600 \(40% من عمولة إيفرست\)/)).toBeInTheDocument()
    expect(dialog.queryByLabelText('سبب الاختلاف عن جدول الوكيل')).not.toBeInTheDocument()

    fireEvent.change(dialog.getByLabelText('العمولة'), { target: { value: '500' } })
    const reason = dialog.getByLabelText('سبب الاختلاف عن جدول الوكيل')
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(calls).toHaveLength(0)

    fireEvent.change(reason, { target: { value: ' الوكيل قبل بأقل ' } })
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(calls[0]).toEqual({
      url: '/api/enrollments/e1/commission',
      method: 'PUT',
      body: { amount: { amount: 500, currency: 'USD' }, reason: 'الوكيل قبل بأقل' },
    })
  })

  it("names the agent the share is for when a dispute gave the registration to another than the student's", async () => {
    const won: StudentProfile = {
      ...omar,
      enrollments: [{ ...omar.enrollments[0], commission: null, shareAgent: { id: 'a2', name: 'خالد العمر' } }],
    }
    mockApi({ signedIn: officer, routes: routes([], won) })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    expect(card).toHaveTextContent('خالد العمر')
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'حطّ عمولة' })))
    const dialog = screen.getByRole('dialog', { name: 'عمولة الوكيل' })
    expect(dialog).toHaveTextContent('Bahçeşehir University · خالد العمر')
    expect(dialog).not.toHaveTextContent('أحمد العلي')
  })

  it('nobody is owed a share on a registration no agent brought', async () => {
    const nobody: StudentProfile = {
      ...omar,
      enrollments: [{ ...omar.enrollments[0], commission: null, shareAgent: null, canSetCommission: false }],
    }
    mockApi({ signedIn: officer, routes: routes([], nobody) })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    expect(within(card).queryByRole('button', { name: 'حطّ عمولة' })).not.toBeInTheDocument()
    expect(card).not.toHaveTextContent('العمولة')
  })

  it('shows what the table gave and why next to a share that differs', async () => {
    const differs: StudentProfile = {
      ...omar,
      enrollments: [{ ...omar.enrollments[0], commission: { ...omar.enrollments[0].commission!, agreed: { amount: 600, currency: 'USD' }, differenceReason: 'اتفاق خاص' } }],
    }
    mockApi({ signedIn: officer, routes: routes([], differs) })
    await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    expect(within(card).getByText(/بجدول الوكيل \$600/)).toHaveTextContent('السبب: اتفاق خاص')
  })

  it('says everything wrong with an enrollment at once', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: officer, routes: routes(calls) })
    await renderApp('/students/s1')
    const enroll = await screen.findByRole('button', { name: '+ تسجيل قديم' })
    await act(async () => fireEvent.click(enroll))
    const dialog = screen.getByRole('dialog', { name: 'تسجيل قديم بجامعة' })
    await within(dialog).findByRole('option', { name: 'Bahçeşehir University' })
    const university = within(dialog).getByLabelText('الجامعة')
    const amount = within(dialog).getByLabelText('قيمة كل قسط')
    const firstDue = within(dialog).getByLabelText('تاريخ أول قسط')
    fireEvent.change(amount, { target: { value: '0' } })
    fireEvent.change(firstDue, { target: { value: '' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))

    expect(university).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(amount).toBeInvalid()
    expect(firstDue).toHaveAccessibleDescription('هالحقل لازم.')
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: الجامعة، قيمة كل قسط، تاريخ أول قسط.')
    expect(calls).toHaveLength(0)
  })

  it('gives admissions every paper in one download, and no one else', async () => {
    const withPapers: StudentProfile = {
      ...omar,
      files: [
        {
          id: 'f1',
          kind: 'Passport',
          file: { id: 'x1', fileName: 'scan.pdf', contentType: 'application/pdf', sizeBytes: 100 },
          uploadedAt: '2026-11-02T10:00:00Z',
          byAgent: true,
          canRemove: false,
        },
      ],
    }
    mockApi({ signedIn: officer, routes: routes([], withPapers) })
    const view = await renderApp('/students/s1')
    const zip = await screen.findByRole('link', { name: 'نزّل كل الأوراق' })
    expect(zip).toHaveAttribute('href', '/api/students/s1/papers.zip')
    expect(zip).toHaveAttribute('title', expect.stringContaining('STU-000001'))
    view.unmount()

    mockApi({ signedIn: staff, routes: routes([], withPapers) })
    await renderApp('/students/s1')
    await screen.findByRole('heading', { name: 'أوراق الطالب' })
    expect(screen.queryByRole('link', { name: 'نزّل كل الأوراق' })).not.toBeInTheDocument()
  })

  it('keeps a cancelled registration as it was, with nothing to do on it but take the unpaid share off', async () => {
    const calls: Call[] = []
    const deputy: CurrentUser = { ...staff, permissions: ['enrollments.manage', 'applications.edit_registered', 'students.edit'] }
    const live = omar.enrollments[0]
    const kept: StudentProfile = {
      ...omar,
      enrollments: [
        {
          ...live,
          cancelled: { at: '2026-11-10T09:00:00Z', by: 'نائب المدير', reason: 'الطالب غيّر رأيه' },
          canSetCommission: false,
          canClearCommission: true,
          installments: [{ ...live.installments[1], status: 'AwaitingReceipt', canEdit: false, canDelete: false }],
        },
      ],
    }
    mockApi({ signedIn: deputy, routes: routes(calls, kept) })
    await renderApp('/students/s1')

    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    expect(within(card).getByRole('note')).toHaveTextContent(/نائب المدير.*الطالب غيّر رأيه/)
    // The deputy changes a registration and runs its plan, and gets none of it on a cancelled one.
    for (const name of ['تعديل', 'حذف', '+ قسط', 'تسجيل دفعة']) expect(within(card).queryByRole('button', { name })).not.toBeInTheDocument()
    // Its unpaid installment isn't chased as a missing receipt, and its share isn't shown as owed.
    expect(within(within(card).getAllByRole('row')[1]).getByText('ملغي')).toBeInTheDocument()
    expect(within(card).getByText('التسجيل ملغي')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'شيل العمولة' })))
    const dialog = screen.getByRole('dialog', { name: /شيل عمولة الوكيل/ })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حذف' })))
    expect(calls[0]).toMatchObject({ url: '/api/enrollments/e1/commission', method: 'PUT', body: { amount: null, reason: null } })
  })

  it('asks for a day before the books opened on a registration entered by hand', async () => {
    const calls: Call[] = []
    const refusal: Route = (url, method) =>
      method === 'POST' && url.endsWith('/enrollments') ? json({ title: 'x', errors: { enrolledOn: ['Dated before the books opened.'] } }, 400) : undefined
    mockApi({ signedIn: officer, routes: [refusal, ...routes(calls, { ...omar, handRegistrationsBefore: '2026-11-16' })] })
    await renderApp('/students/s1')
    const enroll = await screen.findByRole('button', { name: '+ تسجيل قديم' })
    await act(async () => fireEvent.click(enroll))
    const dialog = screen.getByRole('dialog', { name: 'تسجيل قديم بجامعة' })

    // It says what it is for, and the day is asked for: never today, and not after the day before the books opened.
    expect(within(dialog).getByRole('note')).toHaveTextContent(/للتسجيلات القديمة فقط.*16.*التسجيل الجديد بيجي من طلب/)
    const day = within(dialog).getByLabelText('تاريخ التسجيل')
    expect(day).toHaveValue('')
    expect(day).toHaveAttribute('max', '2026-11-15')

    // What the API refuses is said on the field, in the reader's language.
    await within(dialog).findByRole('option', { name: 'Bahçeşehir University' })
    fireEvent.change(within(dialog).getByLabelText('الجامعة'), { target: { value: 'u1' } })
    fireEvent.change(day, { target: { value: '2026-11-15' } })
    fireEvent.change(within(dialog).getByLabelText('عدد الأقساط'), { target: { value: '0' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(await within(dialog).findByText(/تاريخه لازم يكون قبل يوم فتح الدفاتر/)).toBeInTheDocument()
  })

  it('cancels a registration entered by hand with a reason, and offers that to the deputy and the CEO only', async () => {
    const calls: Call[] = []
    const deputy: CurrentUser = { ...staff, permissions: ['enrollments.manage', 'applications.edit_registered', 'students.edit'] }
    let answer: Response | undefined = json({ title: 'x', code: 'receipt_pending' }, 409)
    const cancel: Route = (url, method) => (method === 'POST' && url.endsWith('/cancel') ? answer : undefined)
    mockApi({ signedIn: deputy, routes: [cancel, ...routes(calls)] })
    const view = await renderApp('/students/s1')
    const card = (await screen.findByRole('heading', { name: 'Bahçeşehir University' })).closest('section')!
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'إلغاء التسجيل' })))
    const dialog = screen.getByRole('dialog', { name: 'إلغاء التسجيل بـ Bahçeşehir University؟' })
    expect(within(dialog).getByText(/بيضل التسجيل بأقساطه ووصولاته متل ما هو/)).toBeInTheDocument()

    // The reason is required, and a receipt under review is decided first.
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'سبب الإلغاء' }), { target: { value: ' الطالب ترك الجامعة ' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء التسجيل' })))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('ناطر المراجعة')
    answer = undefined
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء التسجيل' })))
    expect(calls.at(-1)).toEqual({ url: '/api/enrollments/e1/cancel', method: 'POST', body: { reason: 'الطالب ترك الجامعة' } })
    view.unmount()

    // Not whoever only adds registrations, and not on one that came from an application: that one is cancelled there.
    mockApi({ signedIn: officer, routes: routes([]) })
    const theirs = await renderApp('/students/s1')
    await screen.findByRole('heading', { name: 'Bahçeşehir University' })
    expect(screen.queryByRole('button', { name: 'إلغاء التسجيل' })).not.toBeInTheDocument()
    theirs.unmount()
    mockApi({ signedIn: deputy, routes: routes([], { ...omar, enrollments: [{ ...omar.enrollments[0], fromApplication: true }] }) })
    await renderApp('/students/s1')
    await screen.findByRole('heading', { name: 'Bahçeşehir University' })
    expect(screen.queryByRole('button', { name: 'إلغاء التسجيل' })).not.toBeInTheDocument()
  })

  it('deletes a student with no enrollments and goes back to the list', async () => {
    const calls: Call[] = []
    const empty = { ...omar, enrollments: [] }
    let deleted = false
    let askedAfterDelete = 0
    // Once deleted, the profile 404s like the real API.
    const gone: Route = (url, method) => {
      if (method === 'DELETE') deleted = true
      if (!deleted || method !== 'GET' || !url.endsWith('/api/students/s1')) return undefined
      askedAfterDelete++
      return json({ title: 'Not Found' }, 404)
    }
    mockApi({ signedIn: officer, routes: [gone, ...routes(calls, empty)] })
    const { router } = await renderApp('/students/s1')
    const del = await screen.findByRole('button', { name: 'حذف' })
    await act(async () => fireEvent.click(del))
    const dialog = screen.getByRole('dialog', { name: 'حذف عمر الشامي؟' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حذف' })))
    expect(calls[0]).toMatchObject({ url: '/api/students/s1', method: 'DELETE' })
    await waitFor(() => expect(router.state.location.pathname).toBe('/students'))
    // The deleted student's page isn't reloaded (it would 404 and show "not found" on the way out).
    expect(askedAfterDelete).toBe(0)
    expect(screen.queryByRole('heading', { name: 'الصفحة مو موجودة' })).not.toBeInTheDocument()
  })
})

describe('Installment plan', () => {
  it('keeps the day of month where it can', () => {
    expect(addMonths('2026-01-31', 1)).toBe('2026-02-28')
    expect(addMonths('2026-11-15', 3)).toBe('2027-02-15')
    expect(buildPlan(2, 100, 'EUR', '2026-09-01', 6)).toEqual([
      { amount: 100, currency: 'EUR', dueOn: '2026-09-01' },
      { amount: 100, currency: 'EUR', dueOn: '2027-03-01' },
    ])
  })
})
