import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { downloadPdf } from '../../programs/api'
import { emptyFilter, type ProgramRow } from '../../programs/types'
import { agent, json, mockApi, renderApp, type Route } from '../../test/utils'

const base: ProgramRow = {
  id: 'p1',
  universityId: 'u1',
  university: 'Istanbul Medipol University',
  universityHasLogo: true,
  country: 'Turkey',
  city: 'Istanbul',
  name: 'Computer Engineering',
  faculty: 'Engineering and Natural Sciences',
  degree: 'Bachelor',
  language: 'English',
  languageNote: null,
  currency: 'USD',
  annualFee: 6500,
  advancePayment: 5525,
  prepSchool: null,
  deposit: null,
  feesNote: null,
  thesis: null,
  distance: false,
  evening: false,
  status: 'Available',
  durationYears: 4,
  academicYear: '2026-2027',
  notes: null,
}

const rows: ProgramRow[] = [
  base,
  { ...base, id: 'p2', name: 'Dentistry', language: 'TurkishEnglish', languageNote: '70%TR-30%EN', annualFee: 25000, advancePayment: null, status: 'QuotaFull', evening: true },
]

const options = {
  universities: [{ id: 'u1', name: 'Istanbul Medipol University' }],
  majors: ['Computer Engineering', 'Dentistry'],
  countries: ['Turkey'],
  cities: ['Istanbul'],
  degrees: ['Bachelor', 'Master'],
  languages: ['English', 'TurkishEnglish'],
}

function routes(calls: string[], pdf: () => Response = () => new Response('%PDF-1.4', { headers: { 'Content-Type': 'application/pdf' } })): Route[] {
  return [
    (url) => {
      if (url.startsWith('/api/programs/pdf')) {
        calls.push(url)
        return pdf()
      }
      return undefined
    },
    (url) => (url.endsWith('/api/programs/filters') ? json(options) : undefined),
    (url) => {
      if (!url.startsWith('/api/programs?')) return undefined
      calls.push(url)
      return json({ items: rows, total: 2, page: 1, pageSize: 50 })
    },
  ]
}

describe('Portal: university fees', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:pdf')
    URL.revokeObjectURL = vi.fn()
  })
  afterEach(() => vi.unstubAllGlobals())

  it('shows programs with fees, N/A and status', async () => {
    mockApi({ signedIn: agent, routes: routes([]) })
    await renderApp('/portal/programs')

    const first = (await screen.findByText(/بكالوريوس Computer Engineering/)).closest('li')!
    expect(within(first).getByText('$6,500')).toBeInTheDocument()
    expect(within(first).getByText('$5,525')).toBeInTheDocument()
    expect(within(first).getAllByText('N/A')).toHaveLength(2)
    expect(within(first).getByText('متاح')).toBeInTheDocument()
    const second = screen.getByText(/Dentistry/).closest('li')!
    expect(within(second).getByText('المقاعد ممتلئة')).toBeInTheDocument()
    expect(within(second).getByText(/70%TR-30%EN/, { selector: 'h3' })).toBeInTheDocument()
    expect(screen.getByText('برنامجين')).toBeInTheDocument()
  })

  it('filters through the dialog and shows chips', async () => {
    const calls: string[] = []
    mockApi({ signedIn: agent, routes: routes(calls) })
    await renderApp('/portal/programs')
    await screen.findByText(/بكالوريوس Computer Engineering/)

    await act(async () => fireEvent.click(screen.getByRole('button', { name: /فلترة/ })))
    const dialog = screen.getByRole('dialog', { name: 'فلترة البرامج' })
    await within(dialog).findByRole('option', { name: 'ماجستير' })
    fireEvent.change(within(dialog).getByLabelText('الدرجة'), { target: { value: 'Bachelor' } })
    fireEvent.change(within(dialog).getByLabelText('اللغة'), { target: { value: 'English' } })
    fireEvent.click(within(within(dialog).getByRole('group', { name: 'مسائي' })).getByRole('button', { name: 'لا' }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'فلترة' })))

    await waitFor(() => expect(calls.at(-1)).toBe('/api/programs?degree=Bachelor&language=English&evening=false&page=1'))
    const chips = screen.getByRole('list', { name: 'الفلاتر المختارة' })
    expect(within(chips).getByText('بكالوريوس')).toBeInTheDocument()
    expect(within(chips).getByText('إنكليزي')).toBeInTheDocument()
  })

  it('removing a chip clears that filter', async () => {
    const calls: string[] = []
    mockApi({ signedIn: agent, routes: routes(calls) })
    await renderApp('/portal/programs')
    await screen.findByText(/بكالوريوس Computer Engineering/)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: /فلترة/ })))
    const dialog = screen.getByRole('dialog', { name: 'فلترة البرامج' })
    await within(dialog).findByRole('option', { name: 'ماجستير' })
    fireEvent.change(within(dialog).getByLabelText('الدرجة'), { target: { value: 'Master' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'فلترة' })))

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'شيل ماجستير' })))
    await waitFor(() => expect(calls.at(-1)).toBe('/api/programs?page=1'))
  })

  it('downloads the PDF with the filters and language', async () => {
    const calls: string[] = []
    mockApi({ signedIn: agent, routes: routes(calls) })
    await renderApp('/portal/programs')
    await screen.findByText(/بكالوريوس Computer Engineering/)
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'dent' } })
    await waitFor(() => expect(calls.at(-1)).toBe('/api/programs?search=dent&page=1'))

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تنزيل PDF' })))
    await waitFor(() => expect(calls).toContain('/api/programs/pdf?search=dent&lang=ar'))
    await waitFor(() => expect(URL.createObjectURL).toHaveBeenCalled())
  })

  it('follows the URL when the quick search links here again', async () => {
    const calls: string[] = []
    mockApi({ signedIn: agent, routes: routes(calls) })
    const { router } = await renderApp('/portal/programs?search=dent')
    await waitFor(() => expect(calls.at(-1)).toBe('/api/programs?search=dent&page=1'))
    expect(screen.getByRole('searchbox')).toHaveValue('dent')

    await act(() => router.navigate('/portal/programs?university=u1'))
    await waitFor(() => expect(calls.at(-1)).toBe('/api/programs?university=u1&page=1'))
    expect(screen.getByRole('searchbox')).toHaveValue('')
  })

  it('names the PDF with the Istanbul date, not the UTC one', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-12-12T22:30:00Z')) // 01:30 on the 13th in Istanbul
    const names: string[] = []
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      names.push(this.download)
    })
    try {
      mockApi({ signedIn: agent, routes: routes([]) })
      await downloadPdf(emptyFilter, 'ar')
      expect(names).toEqual(['everest-programs-2026-12-13.pdf'])
    } finally {
      click.mockRestore()
      vi.useRealTimers()
    }
  })

  it('too many rows shows the narrow-down message', async () => {
    mockApi({ signedIn: agent, routes: routes([], () => json({ title: 'x', code: 'too_many_rows' }, 400)) })
    await renderApp('/portal/programs')
    await screen.findByText(/بكالوريوس Computer Engineering/)
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تنزيل PDF' })))
    expect(await screen.findByText(/أكتر من 1000 برنامج/)).toBeInTheDocument()
  })

  it('menu shows أقساط الجامعات and دفعات طلابي', async () => {
    mockApi({ signedIn: agent, routes: routes([]) })
    await renderApp('/portal/programs')
    expect(await screen.findByRole('link', { name: 'أقساط الجامعات' })).toHaveAttribute('href', '/portal/programs')
    expect(screen.getByRole('link', { name: 'دفعات طلابي' })).toHaveAttribute('href', '/portal/installments')
  })
})
