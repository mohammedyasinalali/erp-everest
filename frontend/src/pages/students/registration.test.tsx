import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { intakesFrom, nextFall } from '../../applications/intakes'
import type { StudentFile, StudentFileKind } from '../../applications/types'
import type { ProgramRow } from '../../programs/types'
import type { StudentProfile } from '../../students/types'
import { agent, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

/** Someone who opens students' files. */
const registrar = { ...staff, permissions: ['students.edit' as const] }

type Call = { url: string; method: string; body: unknown }
const slow = { timeout: 5000 }

const paper = (kind: StudentFileKind): StudentFile => ({
  id: `file-${kind}`,
  kind,
  file: { id: `stored-${kind}`, fileName: `${kind}.pdf`, contentType: 'application/pdf', sizeBytes: 2048 },
  uploadedAt: '2026-12-21T10:00:00Z',
  byAgent: false,
  canRemove: true,
})
const basics = (['Passport', 'NationalId', 'Diploma', 'Transcript'] as const).map(paper)

const student: StudentProfile = {
  id: 's9',
  code: 'STU-000009',
  fullName: 'هادي منصور',
  firstName: 'هادي',
  lastName: 'منصور',
  nationality: null,
  passportNumber: 'N1234567',
  passportCountry: 'SY',
  phone: null,
  email: null,
  agent: null,
  createdAt: '2026-12-21T10:00:00Z',
  birthDate: null,
  files: [],
  applications: [],
  enrollments: [],
  canChangePassport: true,
  canEdit: true,
  canMoveAgent: true,
  canSetCommission: false,
  applicant: { degree: 'Bachelor', gender: null, fatherName: null, motherName: null },
}

const program = (id: string, over: Partial<ProgramRow> = {}): ProgramRow => ({
  id,
  universityId: `u-${id}`,
  university: `University ${id}`,
  universityHasLogo: false,
  country: 'Turkey',
  city: 'Istanbul',
  name: 'Computer Engineering',
  faculty: null,
  degree: 'Bachelor',
  language: 'English',
  languageNote: null,
  currency: 'USD',
  annualFee: 5000,
  advancePayment: null,
  prepSchool: null,
  deposit: null,
  feesNote: null,
  thesis: null,
  distance: false,
  evening: false,
  status: 'Available',
  durationYears: 4,
  academicYear: null,
  notes: null,
  ...over,
})

function routes(calls: Call[], profile: () => StudentProfile, programs: ProgramRow[] = [], onSend?: Route): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      const body = init?.body instanceof FormData ? Object.fromEntries(init.body) : init?.body ? JSON.parse(String(init.body)) : undefined
      calls.push({ url, method, body })
      return onSend?.(url, method, init) ?? json({ ...profile(), id: 's9' }, 201)
    },
    (url) => (/\/students\/s9$/.test(url) ? json({ ...profile(), papersOnFile: profile().files.map((f) => f.kind) }) : undefined),
    (url) => (url.includes('/api/agents?') ? json([]) : undefined),
    (url) =>
      url.endsWith('/api/programs/filters')
        ? json({ universities: [], majors: [], countries: [], cities: [], degrees: ['Bachelor', 'Master'], languages: ['English'] })
        : undefined,
    (url) => (url.includes('/api/programs?') ? json({ items: programs, total: programs.length, page: 1, pageSize: 50 }) : undefined),
  ]
}

describe('Registering a student', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('saves the details first and goes on to the papers', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: registrar, routes: routes(calls, () => student) })
    const { router } = await renderApp('/students/new')

    fireEvent.change(await screen.findByLabelText('الاسم', {}, slow), { target: { value: ' هادي ' } })
    fireEvent.change(screen.getByLabelText('الكنية'), { target: { value: 'منصور ' } })
    fireEvent.change(screen.getByLabelText('رقم الجواز'), { target: { value: 'N1234567' } })
    fireEvent.change(screen.getByLabelText('بلد إصدار الجواز'), { target: { value: 'SY' } })
    fireEvent.change(screen.getByLabelText('اسم الأب'), { target: { value: 'سامر' } })
    expect(screen.getByRole('button', { name: /البرامج/ })).toBeDisabled()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'التالي: الأوراق' })))

    expect(calls[0]).toMatchObject({
      url: '/api/students',
      method: 'POST',
      body: { firstName: 'هادي', lastName: 'منصور', passportNumber: 'N1234567', passportCountry: 'SY', degree: 'Bachelor', fatherName: 'سامر', gender: null, agentId: null },
    })
    await waitFor(() => expect(router.state.location.pathname).toBe('/students/s9/register'))
    expect(await screen.findByRole('heading', { name: 'الأوراق المطلوبة: بكالوريوس' })).toBeInTheDocument()
  })

  it('says under each field what is wrong, all at once', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: registrar, routes: routes(calls, () => student) })
    await renderApp('/students/new')

    const passport = await screen.findByLabelText('رقم الجواز', {}, slow)
    const email = screen.getByLabelText('الإيميل (اختياري)')
    fireEvent.change(passport, { target: { value: 'k' } })
    fireEvent.change(email, { target: { value: 'k' } })
    const next = screen.getByRole('button', { name: 'التالي: الأوراق' })
    await act(async () => fireEvent.click(next))

    expect(calls).toHaveLength(0)
    expect(screen.getByRole('textbox', { name: 'الاسم' })).toHaveAccessibleDescription('هالحقل لازم.')
    expect(screen.getByRole('textbox', { name: 'الكنية' })).toHaveAccessibleDescription('هالحقل لازم.')
    expect(screen.getByRole('textbox', { name: 'الاسم' })).toHaveFocus()
    expect(passport).toHaveAccessibleDescription('رقم الجواز قصير: لازم يكون 5 أحرف وأرقام على الأقل.')
    expect(screen.getByRole('combobox', { name: 'بلد إصدار الجواز' })).toBeInvalid()
    expect(email).toBeInvalid()
    expect(screen.getByRole('alert')).toHaveTextContent('صلّح هالحقول: الاسم، الكنية، رقم الجواز، بلد إصدار الجواز، الإيميل (اختياري).')

    // Correcting a field clears only its own message.
    fireEvent.change(passport, { target: { value: 'N1234567' } })
    expect(passport).toBeValid()
    expect(email).toBeInvalid()
  })

  it('marks the fields the API refuses', async () => {
    const calls: Call[] = []
    const refuse: Route = () => json({ title: 'One or more validation errors occurred.', errors: { PassportNumber: ['Too short.'], agentId: ['?'] } }, 400)
    mockApi({ signedIn: staff, routes: routes(calls, () => student, [], refuse) })
    await renderApp('/students/s9/register?step=details')

    const next = await screen.findByRole('button', { name: 'التالي: الأوراق' }, slow)
    await act(async () => fireEvent.click(next))
    expect(calls).toHaveLength(1)
    expect(screen.getByRole('textbox', { name: 'رقم الجواز' })).toBeInvalid()
    expect(screen.getByRole('combobox', { name: 'الوكيل' })).toBeInvalid()
    expect(screen.getByRole('alert')).toHaveTextContent('صلّح هالحقول: رقم الجواز، الوكيل.')
  })

  it('asks for each paper the degree needs, and not for translations', async () => {
    const calls: Call[] = []
    let files: StudentFile[] = basics.slice(0, 3)
    mockApi({
      signedIn: staff,
      routes: routes(
        calls,
        () => ({ ...student, files }),
        [],
        (url) => {
          if (!url.endsWith('/files')) return undefined
          files = basics
          return json(paper('Transcript'), 201)
        },
      ),
    })
    await renderApp('/students/s9/register?step=programs')

    // The programs wait for the papers, whatever the link says.
    expect(await screen.findByText('ناقص ورقة', {}, slow)).toBeInTheDocument()
    const next = screen.getByRole('button', { name: 'التالي: البرامج' })
    expect(next).toBeDisabled()

    const input = screen.getByLabelText('ارفع كشف العلامات')
    await act(async () => fireEvent.change(input, { target: { files: [new File(['x'], 'a.txt', { type: 'text/plain' })] } }))
    expect(calls).toHaveLength(0)
    expect(screen.getByRole('alert')).toBeInTheDocument()

    await act(async () => fireEvent.change(input, { target: { files: [new File(['%PDF'], 'grades.pdf', { type: 'application/pdf' })] } }))
    expect(calls[0]).toMatchObject({ url: '/api/students/s9/files', body: { kind: 'Transcript' } })
    await waitFor(() => expect(next).toBeEnabled())
    expect(screen.getByText('الأوراق كاملة')).toBeInTheDocument()
  })

  it.each([
    ['Master', ['شهادة البكالوريوس', 'رسالة التوصية'], ['شهادة الماجستير']],
    ['PhD', ['شهادة البكالوريوس', 'رسالة التوصية', 'شهادة الماجستير'], []],
  ] as const)('a %s needs more papers', async (degree, shown, hidden) => {
    const profile = { ...student, files: basics, applicant: { ...student.applicant, degree } }
    mockApi({ signedIn: staff, routes: routes([], () => profile) })
    await renderApp('/students/s9/register')

    for (const name of shown) expect(await screen.findByLabelText(`ارفع ${name}`, {}, slow)).toBeInTheDocument()
    for (const name of hidden) expect(screen.queryByLabelText(`ارفع ${name}`)).not.toBeInTheDocument()
  })

  it('applies to several programs at once, one per university', async () => {
    const calls: Call[] = []
    const programs = [
      program('A'),
      program('A2', { universityId: 'u-A', university: 'University A', name: 'Law' }),
      program('B'),
      program('C', { status: 'QuotaFull' }),
    ]
    mockApi({
      signedIn: staff,
      routes: routes(calls, () => ({ ...student, files: basics }), programs, (url) => (url.endsWith('/batch') ? json([{}, {}], 201) : undefined)),
    })
    const { router } = await renderApp('/students/s9/register')

    const pick = (name: string) => screen.getByRole('button', { name: `اختار: ${name}` })
    await screen.findByRole('button', { name: 'اختار: University A · Computer Engineering' }, slow)
    expect(screen.getByRole('button', { name: 'قدّم الطلب' })).toBeDisabled()
    expect(screen.queryByRole('button', { name: /اختار: University C/ })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(pick('University A · Computer Engineering')))
    expect(screen.queryByRole('button', { name: 'اختار: University A · Law' })).not.toBeInTheDocument()
    await act(async () => fireEvent.click(pick('University B · Computer Engineering')))
    const fee = screen.getByLabelText(/القسط المتفق عليه.*University B/)
    fireEvent.change(fee, { target: { value: '0' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'قدّم الطلبين' })))
    expect(calls).toHaveLength(0)
    expect(fee).toBeInvalid()
    expect(screen.getByLabelText(/القسط المتفق عليه.*University A/)).toBeValid()
    fireEvent.change(fee, { target: { value: '4500' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'قدّم الطلبين' })))

    expect(calls[0]).toMatchObject({
      url: '/api/students/s9/applications/batch',
      body: { intakeTerm: 'Fall', programs: [{ programId: 'A', fee: null }, { programId: 'B', fee: 4500 }] },
    })
    await waitFor(() => expect(router.state.location.pathname).toBe('/students/s9'))
    // The student's page loads on its own, so its message comes after the address changes.
    expect(await screen.findByText('انبعت الطلبين لقسم القبول.', {}, slow)).toBeInTheDocument()
  })

  it("asks for a master's papers when a master's program is picked for a bachelor's file", async () => {
    mockApi({ signedIn: staff, routes: routes([], () => ({ ...student, files: basics }), [program('M', { degree: 'Master' })]) })
    await renderApp('/students/s9/register')

    const pick = await screen.findByRole('button', { name: /اختار: University M/ }, slow)
    await act(async () => fireEvent.click(pick))
    expect(screen.getByLabelText('ارفع شهادة البكالوريوس')).toBeInTheDocument()
    expect(screen.queryByLabelText('ارفع جواز السفر')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'قدّم الطلب' })).toBeDisabled()
  })

  it('an agent goes through the same steps, at the catalog fee and without choosing an agent', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: agent, routes: routes(calls, () => ({ ...student, files: basics }), [program('A')], (url) => (url.endsWith('/batch') ? json([{}], 201) : undefined)) })
    const { router } = await renderApp('/portal/students/s9/register')

    const pick = await screen.findByRole('button', { name: /اختار: University A/ }, slow)
    await act(async () => fireEvent.click(pick))
    expect(screen.queryByLabelText(/القسط المتفق عليه/)).not.toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'قدّم الطلب' })))
    expect(calls[0].url).toBe('/api/portal/students/s9/applications/batch')
    await waitFor(() => expect(router.state.location.pathname).toBe('/portal/students/s9'))

    await act(() => router.navigate('/portal/students/new'))
    const form = (await screen.findByLabelText('الاسم')).closest('form')!
    expect(within(form).queryByLabelText('الوكيل')).not.toBeInTheDocument()
  })

  it('offers the running semester and the next four, next fall first', () => {
    const december = intakesFrom('2026-12-21')
    expect(december.map((i) => `${i.term} ${i.year}`)).toEqual(['Fall 2026', 'Spring 2027', 'Summer 2027', 'Fall 2027', 'Spring 2028'])
    expect(nextFall(december)).toEqual({ term: 'Fall', year: 2027 })
    expect(intakesFrom('2027-01-10')[0]).toEqual({ term: 'Fall', year: 2026 })
    expect(nextFall(intakesFrom('2027-03-01'))).toEqual({ term: 'Fall', year: 2027 })
  })
})
