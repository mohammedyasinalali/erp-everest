import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import type { ProgramRow } from '../../programs/types'
import { json, mockApi, renderApp, staff, type Route } from '../../test/utils'

/** Someone who keeps the fees catalog. */
const keeper: CurrentUser = { ...staff, position: 'UniversityRelationsManager', permissions: ['programs.manage'] }

const row: ProgramRow = {
  id: 'p1',
  universityId: 'u1',
  university: 'Istanbul Medipol University',
  universityHasLogo: false,
  country: 'Turkey',
  city: 'Istanbul',
  name: 'Computer Engineering',
  faculty: 'Engineering',
  degree: 'Bachelor',
  language: 'English',
  languageNote: null,
  currency: 'USD',
  annualFee: 6500,
  advancePayment: null,
  prepSchool: null,
  deposit: null,
  feesNote: null,
  thesis: null,
  distance: false,
  evening: false,
  status: 'Available',
  durationYears: 4,
  academicYear: '2026-2027',
  notes: 'call the office first',
}

type Call = { url: string; method: string; body: unknown }

const preview = {
  rows: [
    { row: 2, action: 'new', university: 'Özyeğin University', program: 'Bachelor · Law · English', changes: [], error: null },
    { row: 3, action: 'update', university: 'Istanbul Medipol University', program: 'Bachelor · Computer Engineering · English', changes: ['Fees per year: 6500 → 7000'], error: null },
    { row: 4, action: 'error', university: 'X', program: null, changes: [], error: 'Degree: "Doctorate" isn\'t one of the allowed values' },
  ],
  new: 1,
  updated: 1,
  unchanged: 0,
  errors: 1,
  newUniversities: ['Özyeğin University'],
}

function routes(calls: Call[]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      const body = init?.body instanceof FormData ? Object.fromEntries(init.body) : init?.body ? JSON.parse(String(init.body)) : undefined
      calls.push({ url, method, body })
      if (url.endsWith('/import/preview')) return json(preview)
      if (url.endsWith('/import')) return json({ created: 1, updated: 1, skipped: 1 })
      if (method === 'DELETE') return new Response(null, { status: 204 })
      return json(row, method === 'POST' ? 201 : 200)
    },
    (url) => (url.endsWith('/api/programs/filters') ? json({ universities: [], majors: [], countries: [], cities: [], degrees: [], languages: [] }) : undefined),
    (url) => (url.startsWith('/api/programs?') ? json({ items: [row], total: 1, page: 1, pageSize: 50 }) : undefined),
    (url) =>
      url.endsWith('/api/universities')
        ? json([{ id: 'u1', name: 'Istanbul Medipol University', country: 'Turkey', city: 'Istanbul', students: 3, hasLogo: false }])
        : undefined,
  ]
}

describe('Staff: programs and fees', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
  })
  afterEach(() => vi.unstubAllGlobals())

  it('staff see notes and can add, edit and delete a program', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: keeper, routes: routes(calls) })
    await renderApp('/programs')

    expect(await screen.findByText('call the office first')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'البرامج والأقساط' })).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ إضافة برنامج' })))
    let dialog = screen.getByRole('dialog', { name: 'إضافة برنامج' })
    await within(dialog).findByRole('option', { name: 'Istanbul Medipol University' })
    fireEvent.change(within(dialog).getByLabelText('الجامعة'), { target: { value: 'u1' } })
    fireEvent.change(within(dialog).getByLabelText('الاختصاص'), { target: { value: ' Law ' } })
    fireEvent.change(within(dialog).getByLabelText('القسط بالسنة'), { target: { value: '7000' } })
    fireEvent.change(within(dialog).getByLabelText('الدفع المسبق'), { target: { value: '6500' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls[0]).toEqual({
      url: '/api/programs',
      method: 'POST',
      body: {
        universityId: 'u1', name: 'Law', faculty: null, degree: 'Bachelor', language: 'English', languageNote: null,
        currency: 'USD', annualFee: 7000, advancePayment: 6500, prepSchool: null, deposit: null, feesNote: null,
        thesis: null, distance: false, evening: false, status: 'Available', durationYears: null, academicYear: null, notes: null,
      },
    })

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تعديل Computer Engineering' })))
    dialog = screen.getByRole('dialog', { name: 'تعديل البرنامج' })
    expect(within(dialog).getByLabelText('الاختصاص')).toHaveValue('Computer Engineering')
    fireEvent.change(within(dialog).getByLabelText('الحالة'), { target: { value: 'QuotaFull' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls[1]).toMatchObject({ url: '/api/programs/p1', method: 'PUT', body: { status: 'QuotaFull', annualFee: 6500, notes: 'call the office first' } })

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حذف Computer Engineering' })))
    await act(async () => fireEvent.click(within(screen.getByRole('dialog', { name: /حذف/ })).getByRole('button', { name: 'حذف' })))
    expect(calls[2]).toMatchObject({ url: '/api/programs/p1', method: 'DELETE' })
  })

  it('lets staff who do not keep the catalog only browse it', async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/programs')

    expect(await screen.findByText('call the office first')).toBeInTheDocument()
    for (const name of ['+ إضافة برنامج', 'استيراد Excel', 'تعديل Computer Engineering', 'حذف Computer Engineering']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument()
    }
  })

  it('keeps the delete dialog open and shows the error when deleting fails', async () => {
    const failing: Route = (_url, method) => (method === 'DELETE' ? json({ title: 'x' }, 500) : undefined)
    mockApi({ signedIn: keeper, routes: [failing, ...routes([])] })
    await renderApp('/programs')
    const del = await screen.findByRole('button', { name: 'حذف Computer Engineering' })
    await act(async () => fireEvent.click(del))
    const dialog = screen.getByRole('dialog', { name: /حذف/ })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حذف' })))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('ما زبط الحفظ')
    expect(screen.getByRole('dialog', { name: /حذف/ })).toBe(dialog)
  })

  it('thesis only shows for masters', async () => {
    mockApi({ signedIn: keeper, routes: routes([]) })
    await renderApp('/programs')
    await screen.findByText('call the office first')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ إضافة برنامج' })))
    const dialog = screen.getByRole('dialog', { name: 'إضافة برنامج' })
    expect(within(dialog).queryByLabelText('الرسالة')).not.toBeInTheDocument()
    fireEvent.change(within(dialog).getByLabelText('الدرجة'), { target: { value: 'Master' } })
    expect(within(dialog).getByLabelText('الرسالة')).toBeInTheDocument()
  })

  it('marks every wrong field of a program, and the one the API refuses', async () => {
    const calls: Call[] = []
    const refuse: Route = (url, method, init) => {
      if (method !== 'POST' || !url.endsWith('/api/programs')) return undefined
      calls.push({ url, method, body: JSON.parse(String(init?.body)) })
      return json({ title: 'x', errors: { feesNote: ['The fees note is at most 300 characters.'] } }, 400)
    }
    mockApi({ signedIn: keeper, routes: [refuse, ...routes([])] })
    await renderApp('/programs')
    await screen.findByText('call the office first')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: '+ إضافة برنامج' })))
    const dialog = screen.getByRole('dialog', { name: 'إضافة برنامج' })
    await within(dialog).findByRole('option', { name: 'Istanbul Medipol University' })
    const university = within(dialog).getByLabelText('الجامعة')
    const name = within(dialog).getByLabelText('الاختصاص')
    const fee = within(dialog).getByLabelText('القسط بالسنة')
    const advance = within(dialog).getByLabelText('الدفع المسبق')
    const save = within(dialog).getByRole('button', { name: 'حفظ' })

    fireEvent.change(fee, { target: { value: '5000' } })
    fireEvent.change(advance, { target: { value: '6000' } })
    await act(async () => fireEvent.click(save))
    expect(university).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(name).toHaveAccessibleDescription('هالحقل لازم.')
    expect(fee).toBeValid()
    expect(advance).toBeInvalid()
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: الجامعة، الاختصاص، الدفع المسبق')
    expect(calls).toHaveLength(0)

    fireEvent.change(university, { target: { value: 'u1' } })
    fireEvent.change(name, { target: { value: 'Law' } })
    fireEvent.change(advance, { target: { value: '4000' } })
    await act(async () => fireEvent.click(save))
    expect(calls).toHaveLength(1)
    expect(dialog.querySelector('[name=feesNote]')).toBeInvalid()
    expect(dialog).not.toHaveTextContent('at most')
  })

  it('import shows the preview and applies', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: keeper, routes: routes(calls) })
    await renderApp('/programs')
    await screen.findByText('call the office first')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'استيراد Excel' })))
    const dialog = screen.getByRole('dialog', { name: 'استيراد من Excel' })
    expect(within(dialog).getByRole('link', { name: 'نزّل القالب' })).toHaveAttribute('href', '/api/programs/template.xlsx')

    const file = new File(['xlsx'], 'fees.xlsx', { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' })
    await act(async () => fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [file] } }))
    await waitFor(() => expect(calls[0]?.url).toBe('/api/programs/import/preview'))
    expect(await within(dialog).findByText('Fees per year: 6500 → 7000')).toBeInTheDocument()
    expect(within(dialog).getByText(/Doctorate/)).toBeInTheDocument()
    expect(within(dialog).getByText(/Özyeğin University/, { selector: '.notice *, .notice' })).toBeInTheDocument()

    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'تطبيق (2)' })))
    expect(calls[1].url).toBe('/api/programs/import')
    expect(await screen.findByText(/انضاف 1، وتحدّث 1/)).toBeInTheDocument()
  })
})
