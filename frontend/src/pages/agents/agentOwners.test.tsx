import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Market, MarketRef } from '../../agents/markets'
import type { AgentListItem, AgentProfile, AgentTransferRow } from '../../agents/types'
import type { CurrentUser } from '../../auth/types'
import { admin, json, mockApi, renderApp, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const arabManager: CurrentUser = {
  ...admin,
  id: 'm1',
  fullName: 'سمر',
  role: 'Staff',
  position: 'MarketManager',
  permissions: ['agents.create', 'agents.transfer'],
  twoFactorEnabled: false,
}

const arab: MarketRef = { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı' }
const iranian: MarketRef = { id: 'iranian', nameAr: 'السوق الإيراني', nameEn: 'Iranian market', nameTr: 'İran pazarı' }
const market = (of: MarketRef, overrides: Partial<Market> = {}): Market => ({
  ...of,
  isActive: true,
  isFounder: false,
  canAddAgents: true,
  agents: null,
  employees: null,
  ...overrides,
})

const mine: AgentListItem = {
  id: 'ahmad',
  fullName: 'أحمد العلي',
  city: 'إسطنبول',
  country: 'تركيا',
  phone: '+90 532 000 12 34',
  status: 'Active',
  studentCount: 14,
  missingReceipts: 0,
  pendingReview: 0,
  commissionsDue: [],
  market: arab,
  owner: { id: 'm1', name: 'سمر' },
  limited: false,
}

const theirs: AgentListItem = {
  ...mine,
  id: 'reza',
  fullName: 'رضا كريمي',
  city: '',
  phone: '',
  studentCount: 0,
  market: iranian,
  owner: { id: 'm2', name: 'دانا' },
  limited: true,
}

const pending: AgentTransferRow = {
  id: 't1',
  agentId: 'ahmad',
  agentName: 'أحمد العلي',
  from: { id: 'm1', name: 'سمر' },
  to: { id: 'e1', name: 'ليلى' },
  reason: 'إعادة توزيع',
  appliesFromYear: 2027,
  requestedBy: 'سمر',
  requestedAt: '2026-12-10T10:00:00Z',
  status: 'Pending',
  reviewedBy: null,
  reviewedAt: null,
  reviewNote: null,
}

function profile(overrides: Partial<AgentProfile> = {}): AgentProfile {
  return {
    id: 'ahmad',
    fullName: 'أحمد العلي',
    country: 'تركيا',
    city: 'إسطنبول',
    phone: '+90 532 000 12 34',
    email: null,
    status: 'Active',
    contractStartsOn: null,
    contractEndsOn: null,
    notes: null,
    logins: [],
    contacts: [],
    parent: null,
    subAgents: [],
    studentCount: 14,
    newStudentsThisMonth: 0,
    missingReceipts: 0,
    pendingReview: 0,
    dueCommissionCount: 0,
    commissionsDue: [],
    installmentCount: 0,
    documentCount: 0,
    commissionCount: 0,
    market: arab,
    owner: { id: 'e1', name: 'ليلى' },
    owners: [
      { owner: { id: 'e1', name: 'ليلى' }, startedAt: '2026-12-11T10:00:00Z', endedAt: null, reason: 'إعادة توزيع', appliesFromYear: 2027, approvedBy: 'محمود' },
      { owner: { id: 'm1', name: 'سمر' }, startedAt: '2026-07-01T10:00:00Z', endedAt: '2026-12-11T10:00:00Z', reason: null, appliesFromYear: 2026, approvedBy: null },
    ],
    pendingTransfer: null,
    canTransfer: true,
    canApproveTransfer: false,
    canChangeMarket: false, canSeeRates: false,
    ...overrides,
  }
}

function routes(posts: { url: string; body: unknown }[], agent: AgentProfile, extra: Route[] = []): Route[] {
  return [
    ...extra,
    (url, method) => (method === 'GET' && url.endsWith('/api/markets') ? json([market(arab)]) : undefined),
    (url, method, init) => {
      if (method !== 'POST') return undefined
      posts.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return url.includes('/transfers') || url.includes('/agent-transfers/') ? json(agent) : undefined
    },
    (url) => (url.includes('/agents/summary') ? json({ activeAgents: 1, suspendedAgents: 0, pendingReview: 0, missingReceipts: 0, agentsWithMissingReceipts: 0, commissionsDue: [] }) : undefined),
    (url) => (/\/api\/agents\?/.test(url) ? json([mine, theirs]) : undefined),
    (url) => (url.endsWith('/agents/owners') ? json([{ id: 'm1', name: 'سمر', position: 'MarketManager' }, { id: 'e1', name: 'ليلى', position: 'Employee' }]) : undefined),
    (url) => (url.endsWith('/api/agent-transfers') ? json([pending]) : undefined),
    (url) => (url.endsWith('/agents/ahmad') ? json(agent) : undefined),
    (url) => (url.endsWith('/ahmad/installments') ? json([]) : undefined),
  ]
}

describe('Agent account owners', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it("shows the other market's agent with its owner only, and no link to open it", async () => {
    mockApi({ signedIn: arabManager, routes: routes([], profile()) })
    await renderApp('/agents')

    const row = (await screen.findByText('أحمد العلي', {}, slow)).closest('tr')!
    expect(within(row).getByText('سمر')).toBeInTheDocument()
    expect(within(row).getByRole('link', { name: 'أحمد العلي' })).toBeInTheDocument()

    const other = screen.getByText('رضا كريمي').closest('tr')!
    expect(within(other).getByText('دانا')).toBeInTheDocument()
    expect(within(other).getByText('السوق الإيراني')).toBeInTheDocument()
    expect(within(other).queryByRole('link')).not.toBeInTheDocument()
    // Market managers don't review transfers, so the queue stays hidden.
    expect(screen.queryByText(/طلبات نقل حسابات ناطرة/)).not.toBeInTheDocument()
  })

  it('lists transfers waiting for the deputy above the agents', async () => {
    mockApi({ signedIn: admin, routes: routes([], profile()) })
    await renderApp('/agents')
    expect(await screen.findByText('طلبات نقل حسابات ناطرة (1)', {}, slow)).toBeInTheDocument()
    expect(screen.getByText(/من سمر لـ ليلى/)).toBeInTheDocument()
  })

  it('shows the owner with every earlier period on the agent page', async () => {
    mockApi({ signedIn: arabManager, routes: routes([], profile()) })
    await renderApp('/agents/ahmad')

    const card = (await screen.findByRole('heading', { name: 'مسؤول الحساب' }, slow)).closest('section')!
    expect(within(card).getAllByText('ليلى').length).toBeGreaterThan(0)
    expect(within(card).getByText('سجل المسؤولين')).toBeInTheDocument()
    expect(within(card).getByText('سمر')).toBeInTheDocument()
    expect(within(card).getByText(/وافق محمود/)).toBeInTheDocument()
  })

  it('sends a transfer request with the new owner, reason and year', async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: arabManager, routes: routes(posts, profile({ owner: { id: 'm1', name: 'سمر' }, owners: null })) })
    await renderApp('/agents/ahmad')

    const open = await screen.findByRole('button', { name: 'نقل الحساب' }, slow)
    await act(async () => fireEvent.click(open))
    const dialog = await screen.findByRole('dialog')
    const year = new Date().getFullYear()

    // Nothing goes out without a reason.
    const owner = await within(dialog).findByRole('option', { name: 'ليلى' })
    fireEvent.change(owner.closest('select')!, { target: { value: 'e1' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ابعت الطلب' })))
    expect(within(dialog).getByRole('textbox')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(posts).toHaveLength(0)

    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'إعادة توزيع' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ابعت الطلب' })))

    expect(posts).toEqual([
      { url: '/api/agents/ahmad/transfers', body: { toOwnerId: 'e1', reason: 'إعادة توزيع', appliesFromYear: year } },
    ])
  })

  it('lets the deputy approve a waiting transfer', async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: admin, routes: routes(posts, profile({ pendingTransfer: pending, canApproveTransfer: true })) })
    await renderApp('/agents/ahmad')

    expect(await screen.findByText(/ناطر الموافقة/, {}, slow)).toBeInTheDocument()
    // While a request waits there's no second one.
    expect(screen.queryByRole('button', { name: 'نقل الحساب' })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'موافقة' })))
    const dialog = await screen.findByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'موافقة' })))

    expect(posts).toEqual([{ url: '/api/agent-transfers/t1/approve', body: { note: null } }])
  })

  it("adds a market manager's agent to their market without asking", async () => {
    const posts: { url: string; body: unknown }[] = []
    mockApi({ signedIn: arabManager, routes: routes(posts, profile()) })
    await renderApp('/agents')

    const add = await screen.findByRole('button', { name: /أضف وكيل/ }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText('السوق العربي')).toBeInTheDocument()
    expect(dialog.querySelector('[name="marketId"]')).toBeNull()

    const fill = (name: string, value: string) => fireEvent.change(dialog.querySelector(`[name="${name}"]`)!, { target: { value } })
    fill('fullName', 'وكيل جديد')
    fill('country', 'تركيا')
    fill('city', 'إسطنبول')
    fill('phone', '+90 1')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(posts[0]).toMatchObject({ url: '/api/agents', body: { marketId: 'arab' } })
  })

  it('asks which market when there are several, and offers no adding without one', async () => {
    const several: Route = (url, method) =>
      method === 'GET' && url.endsWith('/api/markets')
        ? json([market(arab), market(iranian), market({ id: 'f', nameAr: 'محفظة المؤسس', nameEn: 'f', nameTr: 'f' }, { isFounder: true, canAddAgents: false })])
        : undefined
    mockApi({ signedIn: arabManager, routes: routes([], profile(), [several]) })
    const view = await renderApp('/agents')
    const add = await screen.findByRole('button', { name: /أضف وكيل/ }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = await screen.findByRole('dialog')
    const select = dialog.querySelector('[name="marketId"]') as HTMLSelectElement
    expect([...select.options].map((o) => o.text)).toEqual(['اختار…', 'السوق العربي', 'السوق الإيراني'])
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(select).toHaveAccessibleDescription('اختار من الخيارات.')
    view.unmount()

    const none: Route = (url, method) => (method === 'GET' && url.endsWith('/api/markets') ? json([]) : undefined)
    mockApi({ signedIn: arabManager, routes: routes([], profile(), [none]) })
    await renderApp('/agents')
    await screen.findByText('رضا كريمي', {}, slow)
    expect(screen.queryByRole('button', { name: /أضف وكيل/ })).not.toBeInTheDocument()
  })
})
