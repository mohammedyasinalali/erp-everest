import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AssetsView, FounderEntry, FounderView } from '../../treasury/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: Record<string, unknown> | undefined }

const entry = (over: Partial<FounderEntry>): FounderEntry => ({
  id: 'f1', kind: 'Loan', out: false, balance: 'Loans', amount: 3000, currency: 'USD', on: '2026-11-16', legacyRef: null, movementId: null,
  locationId: null, location: null, note: null, undone: false, undoneReason: null, running: 3000, ...over,
})

const founder: FounderView = {
  today: '2026-12-10',
  lines: [{ currency: 'USD', capital: 20000, loans: 3000, current: -600, netAssets: 30000, afterFounder: 27600 }],
  entries: [
    entry({ id: 'draw', kind: 'Drawing', out: true, balance: 'Current', amount: 600, movementId: 'm9', locationId: 'safe', location: 'الخزنة الرئيسية', running: -600 }),
    entry({ id: 'loan' }),
    entry({ id: 'gone', kind: 'Salary', balance: 'Current', amount: 1500, undone: true, undoneReason: 'مكرر', running: null }),
    entry({ id: 'old', kind: 'Capital', balance: 'Capital', amount: 20000, legacyRef: 'OLD-7', running: 20000 }),
  ],
}

const assets: AssetsView = {
  today: '2026-12-10',
  totals: [{ amount: 2500, currency: 'USD' }],
  items: [
    { id: 'a1', kind: 'Furniture', name: 'مكاتب', place: 'الطابق التاني', responsibleId: '2', responsible: 'سارة', purchasedOn: '2025-05-01', cost: 4000,
      value: 2500, currency: 'USD', legacyRef: 'AST-1', note: null, removedOn: null, removeReason: null },
    { id: 'a2', kind: 'Vehicle', name: 'سيارة', place: null, responsibleId: null, responsible: null, purchasedOn: '2024-01-01', cost: 9000,
      value: 5000, currency: 'USD', legacyRef: null, note: null, removedOn: '2026-10-01', removeReason: 'انباعت' },
  ],
  people: [{ id: '2', name: 'سارة' }],
}

function routes(calls: Call[], refuse?: Response): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/treasury')) return undefined
      const body = init?.body instanceof FormData ? Object.fromEntries(init.body.entries()) : init?.body ? JSON.parse(String(init.body)) : undefined
      calls.push({ url, method, body })
      if (method !== 'GET' && refuse) return refuse
      if (url.includes('/api/treasury/founder')) return json(founder)
      if (url.includes('/api/treasury/assets')) return json(method === 'GET' ? assets : assets.items[0])
      if (url.endsWith('/api/treasury')) return json({ locations: [{ id: 'safe', name: 'الخزنة الرئيسية', currency: 'USD', closedOn: null }] })
      return undefined
    },
  ]
}

describe("The founder's account and the company's assets", { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('keeps capital, loans and the running account apart, with the history behind them', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/treasury/founder')
    const usd = await screen.findByRole('region', { name: 'بالـ USD' }, slow)
    expect(usd).toHaveTextContent('$20,000')
    expect(usd).toHaveTextContent('سحب أكتر من يلي إله')
    expect(usd).toHaveTextContent('$27,600')

    const row = (text: string) => screen.getAllByRole('row').find((r) => r.textContent?.includes(text))!
    // Cash is undone from its safe; what has none is cancelled here, once.
    expect(within(row('سحب')).getByRole('link', { name: 'الخزنة الرئيسية' })).toHaveAttribute('href', '/treasury/locations/safe')
    expect(within(row('سحب')).queryByRole('button')).toBeNull()
    expect(within(row('ملغى: مكرر')).queryByRole('button')).toBeNull()
    await act(async () => fireEvent.click(within(row('OLD-7')).getByRole('button', { name: 'إلغاء' })))
    const dialog = screen.getByRole('dialog')
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'السبب' }), { target: { value: 'غلط' } })
    await act(async () => fireEvent.click(within(dialog).getAllByRole('button', { name: 'إلغاء' }).at(-1)!))
    await waitFor(() => expect(calls.find((c) => c.url.endsWith('/entries/old/cancel'))?.body).toEqual({ reason: 'غلط' }))
  })

  it('asks for the safe only when cash moves, and says what is wrong under its field', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, json({ code: 'founder_exceeds' }, 409)) })
    await renderApp('/treasury/founder')
    const add = await screen.findByRole('button', { name: 'سجّل بند' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = await screen.findByRole('dialog')
    const kind = within(dialog).getByRole('combobox', { name: /البند/ })
    fireEvent.change(kind, { target: { value: 'Salary' } })
    expect(within(dialog).queryByRole('combobox', { name: 'لـ' })).toBeNull()
    fireEvent.change(kind, { target: { value: 'Loan' } })
    fireEvent.click(within(dialog).getByRole('radio', { name: 'من الشركة للمؤسس' }))
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'المبلغ' }), { target: { value: '5000' } })
    fireEvent.change(within(dialog).getByRole('combobox', { name: 'من' }), { target: { value: 'l:safe' } })
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'ليش ما في إثبات' }), { target: { value: 'باليد' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'POST')?.body).toMatchObject({ kind: 'Loan', toFounder: 'true', amount: '5000', locationId: 'safe', exceptionReason: 'باليد' }),
    )
    expect(await within(dialog).findByText(/الزيادة سجّلها سحب/)).toBeInTheDocument()
  })

  it('shows what the company owns, and lets finance change it but not take it off', async () => {
    const calls: Call[] = []
    const finance = { ...staff, permissions: ['treasury.view', 'treasury.record'] as typeof staff.permissions }
    mockApi({ signedIn: finance, routes: routes(calls) })
    await renderApp('/treasury/assets')
    expect(await screen.findByText('المجموع هلأ: $2,500', {}, slow)).toBeInTheDocument()
    expect(screen.getByText(/انباعت/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'ما عاد عنا' })).toBeNull()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تعديل' })))
    const dialog = screen.getByRole('dialog')
    // What was paid for it isn't changed.
    expect(within(dialog).queryByRole('textbox', { name: 'سعر الشراء' })).toBeNull()
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'قيمته هلأ' }), { target: { value: '2000' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toMatchObject({ name: 'مكاتب', responsibleId: '2', value: 2000 }))
  })

  it("never shows the founder's account to anyone but the CEO", async () => {
    const deputy = { ...admin, position: 'Deputy' as typeof admin.position, permissions: admin.permissions!.filter((p) => p !== 'founder.account') }
    const calls: Call[] = []
    mockApi({ signedIn: deputy, routes: routes(calls) })
    await renderApp('/treasury/founder')
    await waitFor(() => expect(screen.queryByRole('heading', { name: 'حساب المؤسس' })).toBeNull())
    expect(calls.some((c) => c.url.includes('/founder'))).toBe(false)
  })
})
