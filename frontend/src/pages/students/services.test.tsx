import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { StudentServicesView } from '../../studentServices/types'
import { amountOrZero } from '../../studentServices/text'
import type { StudentProfile } from '../../students/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const student: StudentProfile = {
  id: 's1',
  fullName: 'عمر الشامي',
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
    expect(within(card).getByText(/الأثر على الربح: \$20/)).toBeInTheDocument()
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
