import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AgentProfile, AgentRate } from '../../agents/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const market = { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı' }
const profile = (over: Partial<AgentProfile>): AgentProfile => ({
  id: 'a1', fullName: 'شركة النور', country: 'تركيا', city: 'إسطنبول', phone: '+90 1', email: null, status: 'Active',
  contractStartsOn: null, contractEndsOn: null, notes: null, studentCount: 3, newStudentsThisMonth: 0, missingReceipts: 0,
  pendingReview: 0, dueCommissionCount: 0, commissionsDue: [], installmentCount: 0, documentCount: 0, commissionCount: 0,
  market, owner: null, owners: [], pendingTransfer: null, canTransfer: false, canApproveTransfer: false, canChangeMarket: false,
  canSeeRates: true, logins: [], contacts: [], parent: null, subAgents: [],
  ...over,
})

const lines: AgentRate[] = [
  { id: 'r1', university: null, program: null, kind: 'PercentOfEverest', value: 40, currency: null, startsOn: '2026-01-01', endsOn: null, note: null },
  { id: 'r2', university: { id: 'u1', name: 'Bahçeşehir University' }, program: null, kind: 'Fixed', value: 500, currency: 'USD', startsOn: '2026-01-01', endsOn: '2026-06-30', note: 'اتفاق الموسم الماضي' },
  { id: 'r3', university: { id: 'u1', name: 'Bahçeşehir University' }, program: { id: 'p1', name: 'Medicine' }, kind: 'PercentOfFee', value: 5, currency: null, startsOn: '2027-01-01', endsOn: null, note: null },
]

function routes(sent: { url: string; method: string; body: unknown }[], over: Partial<AgentProfile> = {}): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET') return undefined
      sent.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return json(lines)
    },
    (url) => (url.endsWith('/agents/a1/rates') ? json(lines) : undefined),
    (url) => (url.endsWith('/agents/a1') ? json(profile(over)) : undefined),
    (url) => (url.endsWith('/installments') ? json([]) : undefined),
    (url) => (url.endsWith('/api/universities') ? json([{ id: 'u1', name: 'Bahçeşehir University', country: 'Turkey', city: 'Istanbul', students: 3 }]) : undefined),
    (url) =>
      url.includes('/api/programs?university=u1')
        ? json({ items: [{ id: 'p1', universityId: 'u1', university: 'Bahçeşehir University', name: 'Medicine', degree: 'Bachelor', language: 'English' }], total: 1, page: 1, pageSize: 50 })
        : undefined,
  ]
}

const card = async () => within((await screen.findByRole('heading', { name: 'جدول عمولات الوكيل' })).closest('section')!)

describe("An agent's own commission table (R05-01)", () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists each line with what it covers, what it gives and when', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/agents/a1')
    const table = await card()
    expect((await table.findByText('كل الجامعات')).closest('li')).toHaveTextContent('40% من عمولة إيفرست')
    const university = table.getByText('Bahçeşehir University').closest('li')!
    expect(university).toHaveTextContent('$500')
    expect(university).toHaveTextContent('منتهي')
    expect(university).toHaveTextContent('اتفاق الموسم الماضي')
    const program = table.getByText('Bahçeşehir University · Medicine').closest('li')!
    expect(program).toHaveTextContent('5% من القسط الدراسي')
    expect(program).toHaveTextContent('لسا ما بلّش')
  })

  it('is not there for who has no business with the agent\'s terms', async () => {
    const fetchMock = mockApi({ signedIn: staff, routes: routes([], { canSeeRates: false }) })
    await renderApp('/agents/a1')
    expect(await screen.findByRole('heading', { name: 'موظفين الوكيل' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'جدول عمولات الوكيل' })).not.toBeInTheDocument()
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/rates'))).toBe(false)
  })

  it('is read without buttons by who enters or approves shares', async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/agents/a1')
    const table = await card()
    await table.findByText('كل الجامعات')
    expect(table.queryByRole('button')).not.toBeInTheDocument()
  })

  it('adds a line for one program, changes a line and deletes one', async () => {
    const sent: { url: string; method: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: routes(sent) })
    await renderApp('/agents/a1')
    const table = await card()

    fireEvent.click(table.getByRole('button', { name: '+ سطر عمولة' }))
    let dialog = within(await screen.findByRole('dialog'))
    // A set amount asks for its currency; a percentage has none.
    expect(dialog.getByLabelText('العملة')).toBeInTheDocument()
    await waitFor(() => expect(within(dialog.getByLabelText('الجامعة')).getAllByRole('option')).toHaveLength(2))
    fireEvent.change(dialog.getByLabelText('الجامعة'), { target: { value: 'u1' } })
    await waitFor(() => expect(within(dialog.getByLabelText('البرنامج')).getAllByRole('option')).toHaveLength(2))
    fireEvent.change(dialog.getByLabelText('البرنامج'), { target: { value: 'p1' } })
    fireEvent.change(dialog.getByLabelText('نوع العمولة'), { target: { value: 'PercentOfEverest' } })
    expect(dialog.queryByLabelText('العملة')).not.toBeInTheDocument()

    // More than the whole of it is caught before anything is sent.
    fireEvent.change(dialog.getByLabelText('النسبة %'), { target: { value: '140' } })
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(sent).toHaveLength(0)
    expect(dialog.getByText('النسبة ما بتزيد عن 100.')).toBeInTheDocument()

    fireEvent.change(dialog.getByLabelText('النسبة %'), { target: { value: '35' } })
    fireEvent.change(dialog.getByLabelText('من تاريخ التسجيل'), { target: { value: '2026-12-01' } })
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(sent[0]).toEqual({
      url: '/api/agents/a1/rates',
      method: 'POST',
      body: { universityId: 'u1', programId: 'p1', kind: 'PercentOfEverest', value: 35, currency: null, startsOn: '2026-12-01', endsOn: null, note: null },
    })
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    fireEvent.click(table.getByRole('button', { name: 'تعديل عمولة Bahçeşehir University' }))
    dialog = within(await screen.findByRole('dialog'))
    expect(dialog.getByLabelText('المبلغ')).toHaveValue(500)
    fireEvent.change(dialog.getByLabelText('المبلغ'), { target: { value: '550' } })
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(sent[1]).toMatchObject({ url: '/api/agents/a1/rates/r2', method: 'PUT', body: { universityId: 'u1', programId: null, kind: 'Fixed', value: 550, currency: 'USD', endsOn: '2026-06-30' } })
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    fireEvent.click(table.getByRole('button', { name: 'حذف عمولة كل الجامعات' }))
    dialog = within(await screen.findByRole('dialog'))
    expect(dialog.getByText('الحصص يلي اندخلت قبل بتضل متل ما هي.')).toBeInTheDocument()
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حذف' })))
    expect(sent[2]).toMatchObject({ url: '/api/agents/a1/rates/r1', method: 'DELETE' })
  })
})
