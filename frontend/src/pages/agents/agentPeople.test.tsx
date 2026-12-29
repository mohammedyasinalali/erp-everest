import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AgentListItem, AgentProfile } from '../../agents/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const market = { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı' }
const main: AgentListItem = {
  id: 'main', fullName: 'شركة النور', city: 'إسطنبول', country: 'تركيا', phone: '+90 1', status: 'Active', studentCount: 3,
  missingReceipts: 0, pendingReview: 0, commissionsDue: [], market, owner: null, limited: false, parent: null,
}
const sub: AgentListItem = { ...main, id: 'sub', fullName: 'فرع عنتاب', studentCount: 1, parent: { id: 'main', name: 'شركة النور' } }
const elsewhere: AgentListItem = { ...main, id: 'other', fullName: 'وكيل سوق تاني', limited: true }

const profile = (over: Partial<AgentProfile>): AgentProfile => ({
  id: 'main', fullName: 'شركة النور', country: 'تركيا', city: 'إسطنبول', phone: '+90 1', email: null, status: 'Active',
  contractStartsOn: null, contractEndsOn: null, notes: null, studentCount: 3, newStudentsThisMonth: 0, missingReceipts: 0,
  pendingReview: 0, dueCommissionCount: 0, commissionsDue: [], installmentCount: 0, documentCount: 0, commissionCount: 0,
  market, owner: null, owners: [], pendingTransfer: null, canTransfer: false, canApproveTransfer: false, canChangeMarket: true, canSeeRates: false,
  logins: [{ id: 'l1', fullName: 'سعاد حداد', email: 'suad@agent.local', isActive: true }],
  contacts: [{ id: 'c1', fullName: 'ماهر سليم', jobTitle: 'المحاسبة', phone: '+90 2', email: null }],
  parent: null,
  subAgents: [{ id: 'sub', fullName: 'فرع عنتاب', status: 'Active', studentCount: 1 }],
  ...over,
})

function routes(sent: { url: string; method: string; body: unknown }[]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET') return undefined
      sent.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return method === 'PUT' && url.endsWith('/agents/sub') ? json(profile({ id: 'sub' })) : new Response(null, { status: 204 })
    },
    (url) => (url.endsWith('/api/markets') ? json([{ ...market, isActive: true, isFounder: false, canAddAgents: true, agents: 1, employees: 1 }]) : undefined),
    (url) => (/\/api\/agents\?/.test(url) ? json([main, sub, elsewhere, { ...main, id: 'second', fullName: 'وكيل تاني' }]) : undefined),
    (url) => (url.endsWith('/installments') ? json([]) : undefined),
    (url) => (url.endsWith('/agents/main') ? json(profile({})) : undefined),
    (url) =>
      url.endsWith('/agents/sub')
        ? json(profile({ id: 'sub', fullName: 'فرع عنتاب', parent: { id: 'main', name: 'شركة النور' }, subAgents: [], logins: [], contacts: [] }))
        : undefined,
  ]
}

const card = async () => within((await screen.findByRole('heading', { name: 'موظفين الوكيل' })).closest('section')!)

describe("An agent's staff and sub-agents (R03-01)", () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists the staff, their sign-ins and the sub-agents', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/agents/main')
    const people = await card()
    expect(people.getByText('ماهر سليم').closest('li')).toHaveTextContent('المحاسبة')
    expect(people.getByText('suad@agent.local')).toBeInTheDocument()
    expect(people.getByRole('link', { name: 'فرع عنتاب' })).toHaveAttribute('href', '/agents/sub')
    expect(people.getByText('طالب واحد')).toBeInTheDocument()
    // Another of its staff can have a sign-in too.
    expect(screen.getByRole('button', { name: 'إضافة حساب دخول' })).toBeInTheDocument()
  })

  it('adds, edits and removes a person', async () => {
    const sent: { url: string; method: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: routes(sent) })
    await renderApp('/agents/main')
    const people = await card()

    fireEvent.click(people.getByRole('button', { name: '+ إضافة موظف' }))
    let dialog = within(await screen.findByRole('dialog'))
    fireEvent.change(dialog.getByLabelText('الاسم الكامل'), { target: { value: ' هدى ' } })
    fireEvent.change(dialog.getByLabelText('رقم الهاتف'), { target: { value: '+90 3' } })
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(sent[0]).toMatchObject({ method: 'POST', body: { fullName: 'هدى', jobTitle: null, phone: '+90 3', email: null } })
    expect(sent[0].url).toMatch(/\/agents\/main\/contacts$/)
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    fireEvent.click(people.getByRole('button', { name: 'تعديل ماهر سليم' }))
    dialog = within(await screen.findByRole('dialog'))
    expect(dialog.getByLabelText('شغله (اختياري)')).toHaveValue('المحاسبة')
    fireEvent.change(dialog.getByLabelText('شغله (اختياري)'), { target: { value: 'المدير' } })
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حفظ' })))
    expect(sent[1]).toMatchObject({ method: 'PUT', body: { fullName: 'ماهر سليم', jobTitle: 'المدير' } })
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    fireEvent.click(people.getByRole('button', { name: 'حذف ماهر سليم' }))
    dialog = within(await screen.findByRole('dialog'))
    await act(async () => fireEvent.click(dialog.getByRole('button', { name: 'حذف' })))
    expect(sent[2].method).toBe('DELETE')
    expect(sent[2].url).toMatch(/\/contacts\/c1$/)
  })

  it('shows no buttons to who only reads', async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/agents/main')
    expect((await card()).queryByRole('button', { name: /إضافة|تعديل|حذف/ })).not.toBeInTheDocument()
  })

  it('puts an agent under a main agent, or under none', async () => {
    const sent: { url: string; method: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: routes(sent) })
    await renderApp('/agents/sub')
    expect(await screen.findByRole('link', { name: 'شركة النور' })).toHaveAttribute('href', '/agents/main')
    fireEvent.click(screen.getByRole('button', { name: 'تعديل' }))
    const under = await screen.findByLabelText(/وكيل فرعي عند/)
    await waitFor(() => expect(within(under).getAllByRole('option')).toHaveLength(3))
    // Not itself, not another sub-agent, not another market's.
    expect(within(under).getAllByRole('option').map((o) => o.textContent)).toEqual(['وكيل رئيسي', 'شركة النور', 'وكيل تاني'])
    expect(under).toHaveValue('main')
    fireEvent.change(under, { target: { value: '' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حفظ' })))
    expect(sent[0].body).toMatchObject({ parentId: null })
  })

  it('keeps an agent with sub-agents a main one, and names the main agent in the list', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    const { router } = await renderApp('/agents/main')
    fireEvent.click(await screen.findByRole('button', { name: 'تعديل' }))
    await screen.findByRole('dialog')
    expect(screen.queryByLabelText(/وكيل فرعي عند/)).not.toBeInTheDocument()
    await act(() => router.navigate('/agents'))
    expect((await screen.findByText('فرع عنتاب')).closest('tr')).toHaveTextContent('وكيل فرعي عند شركة النور')
  })
})
