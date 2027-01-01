import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { StudentFundingView, StudentServicesView } from '../../studentServices/types'
import { amountOrZero } from '../../studentServices/text'
import type { StudentProfile } from '../../students/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const student: StudentProfile = {
  applicant: { degree: null, gender: null, fatherName: null, motherName: null },
  id: 's1',
  fullName: 'عمر الشامي',
  firstName: 'عمر',
  lastName: 'الشامي',
  nationality: null,
  passportNumber: null,
  phone: null,
  email: null,
  agent: null,
  createdAt: '2026-11-01T10:00:00Z',
  code: 'STU-000001',
  passportCountry: null,
  birthDate: null,
  files: [],
  applications: [],
  canChangePassport: false,
  canEdit: true,
  canMoveAgent: true,
  canSetCommission: false,
  enrollments: [],
}

const view: StudentServicesView = {
  services: [
    {
      id: 'sv1',
      student: { id: 's1', name: 'عمر الشامي' },
      enrollmentId: null,
      university: null,
      kind: 'Translation',
      status: 'Open',
      description: 'الشهادة',
      assignedTo: { id: 'u1', name: 'سارة' },
      dueOn: '2026-11-10',
      doneOn: null,
      late: true,
      currency: 'USD',
      cost: 20,
      price: 0,
      net: 20,
      obligationId: null,
      owed: null,
      note: null,
      createdAt: '2026-11-01T10:00:00Z',
    },
  ],
  documents: [
    {
      id: 'd1',
      studentId: 's1',
      item: 'جواز السفر الأصلي',
      receivedOn: '2026-11-01',
      heldBy: null,
      returnDue: '2026-11-05',
      returnedOn: null,
      overdue: true,
      note: null,
    },
  ],
  cost: [{ amount: 20, currency: 'USD' }],
  charged: [],
  net: [{ amount: 20, currency: 'USD' }],
}

function routes(calls: Call[]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET') return undefined
      calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      if (url.endsWith('/return')) return json({ ...view.documents[0], returnedOn: '2026-11-16', overdue: false })
      return json(view.services[0], method === 'POST' ? 201 : 200)
    },
    (url) => (url.endsWith('/api/students/s1') ? json(student) : undefined),
    (url) => (url.endsWith('/api/students/s1/services') ? json(view) : undefined),
    (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: 'u1', name: 'سارة' }]) : undefined),
  ]
}

describe('Student services', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('accepts zero as an amount, unlike a sale', () => {
    expect(amountOrZero('')).toBe(0)
    expect(amountOrZero('0')).toBe(0)
    expect(amountOrZero('20.5')).toBe(20.5)
    expect(amountOrZero('-1')).toBeNull()
    expect(amountOrZero('1.234')).toBeNull()
  })

  it('shows a free service, what it takes off the profit, and a late document, read-only without the permission', slow, async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/students/s1')

    const card = await screen.findByRole('region', { name: 'الخدمات وعهدة الوثائق' })
    expect(await within(card).findByText('ترجمة')).toBeInTheDocument()
    expect(within(card).getByText('مجانية')).toBeInTheDocument()
    expect(within(card).getByText('متأخرة')).toBeInTheDocument()
    expect(within(card).getByText(/الأثر على الربح: ⁨\$20⁩/)).toBeInTheDocument()
    expect(within(card).getByText('جواز السفر الأصلي')).toBeInTheDocument()
    expect(within(card).getByText('تأخرت الإعادة')).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: '+ خدمة' })).not.toBeInTheDocument()
    expect(within(card).queryByRole('combobox', { name: 'الحالة' })).not.toBeInTheDocument()
  })

  it('records a free translation with its cost and no price', slow, async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/students/s1')

    const card = await screen.findByRole('region', { name: 'الخدمات وعهدة الوثائق' })
    fireEvent.click(await within(card).findByRole('button', { name: '+ خدمة' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText('الخدمة'), { target: { value: 'Translation' } })
    fireEvent.change(within(dialog).getByLabelText('التكلفة على الشركة'), { target: { value: '20' } })
    expect(within(dialog).getByText(/مجانية: ما في دين على الطالب/)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' }))

    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]).toMatchObject({
      url: '/api/students/s1/services',
      method: 'POST',
      body: { kind: 'Translation', cost: 20, price: 0, currency: 'USD', enrollmentId: null },
    })
  })

  it('moves a service, gives a document back, and asks why a service is cancelled', slow, async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/students/s1')

    const card = await screen.findByRole('region', { name: 'الخدمات وعهدة الوثائق' })
    fireEvent.change(await within(card).findByRole('combobox', { name: 'الحالة' }), { target: { value: 'Done' } })
    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]).toMatchObject({ url: '/api/student-services/sv1/status', method: 'POST', body: { status: 'Done' } })

    fireEvent.click(within(card).getByRole('button', { name: 'أُعيدت' }))
    const giveBack = await screen.findByRole('dialog')
    fireEvent.click(within(giveBack).getByRole('button', { name: 'أُعيدت' }))
    await waitFor(() => expect(calls).toHaveLength(2))
    expect(calls[1]).toMatchObject({ url: '/api/document-custody/d1/return', method: 'POST' })

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    fireEvent.click(within(card).getByRole('button', { name: 'إلغاء الخدمة' }))
    const cancel = await screen.findByRole('dialog')
    expect(within(cancel).getByLabelText('السبب')).toBeRequired()
  })
})

describe('Services follow-up', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists open services and documents held, and filters to mine', slow, async () => {
    const fetchMock = mockApi({
      signedIn: admin,
      routes: [(url) => (url.includes('/api/student-services') ? json({ services: view.services, documents: view.documents }) : undefined)],
    })
    await renderApp('/services')

    expect(await screen.findByRole('heading', { name: 'خدمة مفتوحة واحدة' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'عمر الشامي' })).toHaveAttribute('href', '/students/s1')
    expect(screen.getByRole('link', { name: 'جواز السفر الأصلي' })).toBeInTheDocument()
    fireEvent.click(screen.getByLabelText('المسندة إلي فقط'))
    await waitFor(() => expect(fetchMock.mock.calls.some(([u]) => String(u).endsWith('/api/student-services?mine=true'))).toBe(true))
  })
})

describe('Installment funding', () => {
  afterEach(() => vi.unstubAllGlobals())

  const installment = (id: string, number: number) => ({
    id,
    number,
    amount: { amount: 1500, currency: 'USD' as const },
    dueOn: '2026-12-01',
    status: 'Upcoming' as const,
    daysOverdue: 0,
    latestReceipt: null,
    canEdit: true,
    canDelete: true,
  })
  const enrolled: StudentProfile = {
    ...student,
    enrollments: [
      {
        id: 'e1',
        university: { id: 'u1', name: 'Medipol' },
        program: null,
        enrolledOn: '2026-11-01',
        commission: null,
        installments: [installment('i1', 1), installment('i2', 2)],
        total: [],
        paid: [],
        canDelete: false,
      } as never,
    ],
  }
  const funding: StudentFundingView = {
    rows: [
      {
        id: 'f1',
        installmentId: 'i1',
        enrollmentId: 'e1',
        installmentNumber: 1,
        university: 'Medipol',
        currency: 'USD',
        installmentAmount: 1500,
        studentShare: 500,
        cashback: 200,
        advance: 300,
        universityRemaining: 500,
        advanceDueOn: '2026-11-10',
        advanceObligationId: 'o1',
        advanceMovementId: 'm1',
        advanceOwed: 300,
        advanceLate: true,
        responsible: { id: 'u1', name: 'سارة' },
        guarantors: 'أبو أحمد',
        agreement: null,
        note: null,
      },
    ],
    cashback: [{ enrollmentId: 'e1', currency: 'USD', approved: 200, used: 200 }],
  }

  function fundingRoutes(calls: Call[]): Route[] {
    return [
      (url) =>
        url.endsWith('/funding/cash')
          ? json({
              locations: [{ id: 'safe', name: 'الخزنة الرئيسية' }],
              payments: [{ id: 'p1', operationOn: '2026-11-10', amount: 300, free: 300, currency: 'USD', counterparty: 'عمر الشامي', description: null }],
            })
          : undefined,
      (url, method, init) => {
        if (method === 'GET') return undefined
        calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
        return json(funding.rows[0])
      },
      (url) => (url.endsWith('/api/students/s1') ? json(enrolled) : undefined),
      (url) => (url.endsWith('/api/students/s1/services') ? json({ ...view, services: [], documents: [] }) : undefined),
      (url) => (url.endsWith('/api/students/s1/funding') ? json(funding) : undefined),
      (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: 'u1', name: 'سارة' }]) : undefined),
    ]
  }

  it('keeps the student, the cashback and the advance apart and shows what is left for the university', slow, async () => {
    mockApi({ signedIn: staff, routes: fundingRoutes([]) })
    await renderApp('/students/s1')

    const card = await screen.findByRole('region', { name: 'تمويل الأقساط' })
    const row = (await within(card).findByText('Medipol · 1')).closest('tr')!
    expect(within(row).getByText('$500', { selector: 'strong bdi' })).toBeInTheDocument()
    expect(within(row).getByText('السلفة متأخرة')).toBeInTheDocument()
    expect(within(row).getByText('الكفلاء: أبو أحمد')).toBeInTheDocument()
    expect(within(card).getByText('ما في توزيع لهالقسط.')).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'توزيع' })).not.toBeInTheDocument()
  })

  it('offers removing a split whose advance stands only to who may cancel that advance', slow, async () => {
    // The API says whether this user may remove it: with an advance the student owes, that is the deputy or the CEO.
    mockApi({ signedIn: admin, routes: fundingRoutes([]) })
    await renderApp('/students/s1')
    const card = await screen.findByRole('region', { name: 'تمويل الأقساط' })
    const row = (await within(card).findByText('Medipol · 1')).closest('tr')!
    expect(within(row).getByRole('button', { name: 'تعديل' })).toBeInTheDocument()
    expect(within(row).queryByRole('button', { name: 'حذف التوزيع' })).not.toBeInTheDocument()
    fireEvent.click(within(row).getByRole('button', { name: 'تعديل' }))
    expect(await screen.findByRole('dialog')).toHaveTextContent('لتغييرها النائب أو المدير التنفيذي بيحذف التوزيع')
  })

  it('offers it to who may, and says where the payment stays', slow, async () => {
    const mayRemove: Route = (url) =>
      url.endsWith('/api/students/s1/funding') ? json({ ...funding, rows: [{ ...funding.rows[0], canRemove: true }] }) : undefined
    mockApi({ signedIn: admin, routes: [mayRemove, ...fundingRoutes([])] })
    await renderApp('/students/s1')
    const card = await screen.findByRole('region', { name: 'تمويل الأقساط' })
    fireEvent.click(await within(card).findByRole('button', { name: 'حذف التوزيع' }))
    expect(await screen.findByRole('dialog')).toHaveTextContent('بتظهر هنيك مع الدفعات يلي ما عاد معروف لشو')
  })

  it('splits an installment with an advance and its due day', slow, async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: fundingRoutes(calls) })
    await renderApp('/students/s1')

    const card = await screen.findByRole('region', { name: 'تمويل الأقساط' })
    fireEvent.click(await within(card).findByRole('button', { name: 'توزيع' }))
    const dialog = await screen.findByRole('dialog')
    // All the approved cashback is used on installment 1.
    expect(within(dialog).getByLabelText(/^الكاش باك/)).toBeDisabled()
    const share = within(dialog).getByLabelText('مساهمة الطالب')
    const advance = within(dialog).getByLabelText(/^سلفة إيفرست/)
    fireEvent.change(share, { target: { value: '1000' } })
    fireEvent.change(advance, { target: { value: '600' } })
    expect(within(dialog).getByText(/الباقي للجامعة: ⁨\u200e-\$100⁩/)).toBeInTheDocument()
    fireEvent.change(advance, { target: { value: '300' } })
    fireEvent.change(within(dialog).getByLabelText('موعد سداد السلفة'), { target: { value: '2027-02-01' } })
    expect(within(dialog).getByText(/الباقي للجامعة: ⁨\$200⁩/)).toBeInTheDocument()
    // The advance goes out of the treasury, so it says from where.
    fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' }))
    const source = within(dialog).getByRole('combobox', { name: /^السلفة من وين اندفعت/ })
    expect(source).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(calls).toHaveLength(0)
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'الخزنة الرئيسية' })).toBeInTheDocument())
    expect(within(dialog).getByRole('option', { name: /عمر الشامي · باقي \$300/ })).toBeInTheDocument()
    // Who took the money is said with the payment this step posts: one already in the treasury says it there.
    const takenBy = 'مين استلم السلفة، إذا مو الطالب نفسه (اختياري)'
    expect(within(dialog).queryByLabelText(takenBy)).not.toBeInTheDocument()
    fireEvent.change(source, { target: { value: 'm:p1' } })
    expect(within(dialog).queryByLabelText(takenBy)).not.toBeInTheDocument()
    fireEvent.change(source, { target: { value: 'l:safe' } })
    expect(within(dialog).getByLabelText(takenBy)).not.toBeRequired()
    fireEvent.change(within(dialog).getByLabelText(takenBy), { target: { value: ' والد الطالب ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' }))

    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]).toMatchObject({
      url: '/api/installments/i2/funding',
      method: 'PUT',
      body: { studentShare: 1000, cashback: 0, advance: 300, advanceDueOn: '2027-02-01', locationId: 'safe', movementId: null, actualRecipient: 'والد الطالب' },
    })
  })

  it('marks the part of a split the API refuses', slow, async () => {
    const refuse: Route = (_url, method) =>
      method === 'PUT' ? json({ title: 'x', errors: { studentShare: ['The parts add up to more than the installment.'] } }, 400) : undefined
    mockApi({ signedIn: admin, routes: [refuse, ...fundingRoutes([])] })
    await renderApp('/students/s1')
    const card = await screen.findByRole('region', { name: 'تمويل الأقساط' })
    fireEvent.click(await within(card).findByRole('button', { name: 'توزيع' }))
    const dialog = await screen.findByRole('dialog')
    const share = within(dialog).getByLabelText('مساهمة الطالب')
    fireEvent.change(share, { target: { value: '1000' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' }))

    await waitFor(() => expect(share).toBeInvalid())
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: مساهمة الطالب.')
    expect(dialog).not.toHaveTextContent('add up')
  })
})
