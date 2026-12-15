import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, json, mockApi, renderApp, staff, type Route } from '../test/utils'

const results = {
  students: [
    { id: 's1', title: 'عمر الشامي', subtitle: 'أحمد العلي', degree: null, language: null },
    { id: 's2', title: 'عمر حداد', subtitle: null, degree: null, language: null },
  ],
  agents: [{ id: 'a1', title: 'عمر وكيل', subtitle: 'إسطنبول', degree: null, language: null }],
  programs: [{ id: 'p1', title: 'Law', subtitle: 'Altinbas University', degree: 'Bachelor', language: 'Turkish' }],
  universities: [{ id: 'u1', title: 'Omer University', subtitle: 'Istanbul, Turkey', degree: null, language: null }],
  employees: null,
}

function routes(queries: string[]): Route[] {
  return [
    (url) => {
      if (!url.startsWith('/api/search?')) return undefined
      queries.push(url)
      return json(results)
    },
    (url) => (url.endsWith('/api/nav/counts') ? json({ receiptsToReview: 4, studentsMissingReceipts: 3, leaveRequests: 2 }) : undefined),
    (url) => (url.startsWith('/api/programs?') ? json({ items: [], total: 0, page: 1, pageSize: 50 }) : undefined),
  ]
}

describe('Quick search', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('opens with Ctrl+K, searches as you type and opens the chosen result', async () => {
    const queries: string[] = []
    mockApi({ signedIn: staff, routes: routes(queries) })
    const { router } = await renderApp('/')
    await screen.findByRole('button', { name: /ابحث/ })

    // The shortcut is listened for once the layout has settled, which on a slow machine can be after the button shows:
    // press it until the palette opens (opening twice is the same as once).
    await waitFor(() => {
      fireEvent.keyDown(document, { key: 'k', ctrlKey: true })
      expect(screen.getByRole('dialog', { name: 'بحث سريع' })).toBeInTheDocument()
    })
    const dialog = screen.getByRole('dialog', { name: 'بحث سريع' })
    const input = within(dialog).getByRole('combobox')
    fireEvent.change(input, { target: { value: 'عمر' } })
    await waitFor(() => expect(queries.at(-1)).toBe(`/api/search?q=${encodeURIComponent('عمر')}`))
    expect(await within(dialog).findByText('عمر الشامي')).toBeInTheDocument()
    expect(within(dialog).getByText('Altinbas University · بكالوريوس · تركي')).toBeInTheDocument()

    // The first result is selected; the arrow moves down; Enter opens it.
    const options = within(dialog).getAllByRole('option')
    expect(options[0]).toHaveAttribute('aria-selected', 'true')
    fireEvent.keyDown(input, { key: 'ArrowDown' })
    expect(options[1]).toHaveAttribute('aria-selected', 'true')
    await act(async () => fireEvent.keyDown(input, { key: 'Enter' }))
    await waitFor(() => expect(router.state.location.pathname).toBe('/students/s2'))
    expect(screen.queryByRole('dialog', { name: 'بحث سريع' })).not.toBeInTheDocument()
  })

  it('programs and universities open the fees catalog filtered', async () => {
    const queries: string[] = []
    mockApi({ signedIn: staff, routes: routes(queries) })
    const { router } = await renderApp('/')
    const open = await screen.findByRole('button', { name: /ابحث/ })
    await act(async () => fireEvent.click(open))
    const dialog = screen.getByRole('dialog', { name: 'بحث سريع' })
    fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: 'law' } })
    const law = await within(dialog).findByRole('option', { name: /Law/ })
    await act(async () => fireEvent.click(law))
    await waitFor(() => expect(router.state.location.pathname).toBe('/programs'))
    expect(router.state.location.search).toBe('?search=Law')
  })

  it('Escape closes it and short text does not search', async () => {
    const queries: string[] = []
    mockApi({ signedIn: staff, routes: routes(queries) })
    await renderApp('/')
    const open = await screen.findByRole('button', { name: /ابحث/ })
    await act(async () => fireEvent.click(open))
    const dialog = screen.getByRole('dialog', { name: 'بحث سريع' })
    fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: 'ع' } })
    expect(within(dialog).getByText('اكتب حرفين أو أكتر')).toBeInTheDocument()
    fireEvent.keyDown(within(dialog).getByRole('combobox'), { key: 'Escape' })
    expect(screen.queryByRole('dialog', { name: 'بحث سريع' })).not.toBeInTheDocument()
    expect(queries).toEqual([])
  })
})

describe('Quick search keyboard', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('keeps Tab inside the palette and gives focus back when it closes', async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/')
    const open = await screen.findByRole('button', { name: /ابحث/ })
    open.focus()
    await act(async () => fireEvent.click(open))
    const input = within(screen.getByRole('dialog', { name: 'بحث سريع' })).getByRole('combobox')
    expect(input).toHaveFocus()

    const tab = fireEvent.keyDown(input, { key: 'Tab' })
    expect(tab).toBe(false) // default (moving focus out) prevented
    expect(input).toHaveFocus()
    expect(fireEvent.keyDown(input, { key: 'Tab', shiftKey: true })).toBe(false)
    expect(input).toHaveFocus()

    await act(async () => fireEvent.keyDown(input, { key: 'Escape' }))
    expect(open).toHaveFocus()
  })

  it('Enter right after typing opens a result for the new text, not the old one', async () => {
    const queries: string[] = []
    mockApi({
      signedIn: staff,
      routes: [
        (url) => {
          if (!url.startsWith('/api/search?')) return undefined
          queries.push(url)
          const q = new URL(url, 'http://x').searchParams.get('q')
          return json(q === 'law' ? { ...results, students: [], agents: [], universities: [] } : results)
        },
        ...routes([]),
      ],
    })
    const { router } = await renderApp('/')
    const open = await screen.findByRole('button', { name: /ابحث/ })
    await act(async () => fireEvent.click(open))
    const dialog = screen.getByRole('dialog', { name: 'بحث سريع' })
    const input = within(dialog).getByRole('combobox')
    fireEvent.change(input, { target: { value: 'عمر' } })
    expect(await within(dialog).findByText('عمر الشامي')).toBeInTheDocument()

    // Within the debounce, the students for "عمر" are still on screen.
    fireEvent.change(input, { target: { value: 'law' } })
    await act(async () => fireEvent.keyDown(input, { key: 'Enter' }))
    await waitFor(() => expect(router.state.location.pathname).toBe('/programs'))
    expect(router.state.location.search).toBe('?search=Law')
  })
})

describe('Menu counts', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows what needs attention next to the menu items', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/')
    expect(await screen.findByLabelText('4 ديكونتات بتستنى مراجعة')).toBeInTheDocument()
    expect(screen.getByLabelText('3 طلاب ناقصهم ديكونت')).toBeInTheDocument()
    expect(screen.getByLabelText('2 طلبات إجازة بتستنى')).toBeInTheDocument()
  })
})

describe('Fees catalog deep link', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('starts with the search from the address', async () => {
    const queries: string[] = []
    mockApi({
      signedIn: staff,
      routes: [(url) => (url.startsWith('/api/programs?') ? (queries.push(url), json({ items: [], total: 0, page: 1, pageSize: 50 })) : undefined)],
    })
    await renderApp('/programs?search=Law&university=u1')
    await waitFor(() => expect(queries[0]).toBe('/api/programs?university=u1&search=Law&page=1'))
  })
})
