import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { duplicateMessage } from '../../applications/text'
import type { ApplicationDetail, ApplicationRow, PortalStudentProfile } from '../../applications/types'
import i18n from '../../i18n'
import { ApiError } from '../../lib/api'
import { agent, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

// The first visit to a lazy page compiles it, which can take a moment in the test runner.
const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const row: ApplicationRow = {
  id: 'p1',
  code: 'EVER-000001',
  student: { id: 's1', name: 'عمر الشامي' },
  studentCode: 'STU-000001',
  university: { id: 'u1', name: 'Bahçeşehir University' },
  program: { id: 'g1', name: 'Computer Engineering' },
  faculty: 'Engineering',
  degree: 'Bachelor',
  language: 'English',
  intakeYear: 2027,
  intakeTerm: 'Fall',
  fee: { amount: 6000, currency: 'USD' },
  stage: 'Submitted',
  stageChangedAt: '2026-12-10T09:00:00Z',
  stageNote: null,
  visaStatus: 'NotStarted',
  offerExpiresOn: null,
  agent: { id: 'a1', name: 'أحمد العلي' },
  createdAt: '2026-12-10T09:00:00Z',
}

const detail: ApplicationDetail = {
  application: row,
  history: [{ from: null, to: 'Submitted', note: null, by: 'أحمد العلي', at: '2026-12-10T09:00:00Z', waitedMinutes: 0 }],
  files: [],
  enrollmentId: null,
  visaNote: null,
  cancelReason: null,
  nextStages: ['MissingPapers', 'PreliminaryAcceptance', 'PaymentUnderReview', 'Rejected'],
  canEdit: true,
  canCancel: true,
  canProcess: true,
}

function body(init?: RequestInit) {
  if (init?.body instanceof FormData) return Object.fromEntries([...init.body.entries()].map(([k, v]) => [k, typeof v === 'string' ? v : 'file']))
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function staffRoutes(calls: Call[]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: body(init) })
      return json(detail)
    },
    (url) =>
      url.includes('/api/applications?')
        ? json({ items: [row], hasMore: false, counts: { Submitted: 1, MissingPapers: 2, FinalAcceptance: 4 } })
        : undefined,
    (url) => (url.endsWith('/api/applications/p1') ? json(detail) : undefined),
  ]
}

describe('Admissions queue', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists open applications with counts per stage', async () => {
    mockApi({ signedIn: staff, routes: staffRoutes([]) })
    await renderApp('/applications')

    expect(await screen.findByText('EVER-000001', {}, slow)).toBeInTheDocument()
    const filters = screen.getByRole('group', { name: 'المرحلة' })
    expect(within(filters).getByRole('button', { name: /المفتوحة\s*3/ })).toHaveAttribute('aria-pressed', 'true')
    expect(within(filters).getByRole('button', { name: /قبول نهائي\s*4/ })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'الطلبات' })).toBeInTheDocument()
  })

  it('asks what is missing before moving to missing papers', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: staff, routes: staffRoutes(calls) })
    await renderApp('/applications/p1')

    const button = await screen.findByRole('button', { name: 'في نقص أوراق' }, slow)
    await act(async () => fireEvent.click(button))
    const dialog = screen.getByRole('dialog', { name: 'في نقص أوراق' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    const missing = within(dialog).getByRole('textbox', { name: 'شو الناقص؟' })
    expect(missing).toHaveAccessibleDescription('هالحقل لازم.')
    expect(calls).toHaveLength(0)

    fireEvent.change(missing, { target: { value: 'كشف العلامات' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls[0]).toEqual({ url: '/api/applications/p1/stage', method: 'POST', body: { stage: 'MissingPapers', note: 'كشف العلامات' } }),
    )
  })

  it('will not cancel without a reason and its notes', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: staff, routes: staffRoutes(calls) })
    await renderApp('/applications/p1')

    const button = await screen.findByRole('button', { name: 'إلغاء الطلب' }, slow)
    await act(async () => fireEvent.click(button))
    const dialog = screen.getByRole('dialog', { name: 'إلغاء EVER-000001' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء الطلب' })))
    const reason = within(dialog).getByRole('textbox', { name: 'السبب' })
    expect(reason).toHaveAccessibleDescription('هالحقل لازم.')
    expect(calls).toHaveLength(0)

    // The reason alone isn't enough: what happened is written down too.
    fireEvent.change(reason, { target: { value: 'غيّر رأيه' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء الطلب' })))
    const notes = within(dialog).getByRole('textbox', { name: 'ملاحظات' })
    expect(notes).toHaveAccessibleDescription('هالحقل لازم.')
    expect(calls).toHaveLength(0)

    fireEvent.change(notes, { target: { value: 'اتصل وقال رح يدرس ببلده' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء الطلب' })))
    await waitFor(() =>
      expect(calls[0]).toEqual({
        url: '/api/applications/p1/cancel',
        method: 'POST',
        body: { reason: 'غيّر رأيه', notes: 'اتصل وقال رح يدرس ببلده' },
      }),
    )
  })

  it('tells staff whose file a duplicate passport is', async () => {
    mockApi({
      signedIn: { ...staff, permissions: ['students.edit'] },
      routes: [
        (url, method) =>
          url === '/api/students' && method === 'POST'
            ? json(
                {
                  title: 'Duplicate',
                  code: 'duplicate_passport',
                  studentId: 's1',
                  studentCode: 'STU-000001',
                  studentName: 'عمر الشامي',
                  owner: 'أحمد العلي',
                },
                409,
              )
            : undefined,
        (url) => (url.includes('/api/agents?') ? json([]) : undefined),
      ],
    })
    await renderApp('/students/new')

    fireEvent.change(await screen.findByLabelText('الاسم', {}, slow), { target: { value: 'عمر' } })
    fireEvent.change(screen.getByLabelText('الكنية'), { target: { value: 'الشامي' } })
    fireEvent.change(screen.getByLabelText('رقم الجواز'), { target: { value: 'n 123-456' } })
    fireEvent.change(screen.getByLabelText('بلد إصدار الجواز'), { target: { value: 'SY' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'التالي: الأوراق' })))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('عمر الشامي (STU-000001)')
    expect(alert).toHaveTextContent('المسؤول: أحمد العلي')
    expect(within(alert).getByRole('link', { name: 'افتح ملفه' })).toHaveAttribute('href', '/students/s1')
  })
})

const portalStudent: PortalStudentProfile = {
  id: 's1',
  code: 'STU-000001',
  fullName: 'عمر الشامي',
  firstName: 'عمر',
  lastName: 'الشامي',
  nationality: 'سوريا',
  passportNumber: 'N123456',
  passportCountry: 'SY',
  birthDate: null,
  phone: null,
  email: null,
  files: [],
  applications: [row],
  applicant: { degree: null, gender: null, fatherName: null, motherName: null },
  papersOnFile: ['Passport'],
}

describe('Agent portal applications', () => {
  afterEach(() => vi.unstubAllGlobals())

  it("tells a student's code only when the file is someone else's", () => {
    const err = new ApiError(409, 'duplicate_passport', '', {}, { studentCode: 'ST-9' })
    const { text, studentId } = duplicateMessage(err, i18n.t)!
    expect(text).toContain('ST-9')
    expect(text).not.toContain('undefined')
    expect(studentId).toBeUndefined()
  })

  it('shows the student file with its applications and papers', async () => {
    mockApi({ signedIn: agent, routes: [(url) => (url.endsWith('/api/portal/students/s1') ? json(portalStudent) : undefined)] })
    await renderApp('/portal/students/s1')

    expect(await screen.findByRole('heading', { name: /عمر الشامي/ }, slow)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'افتح الطلب EVER-000001: Bahçeşehir University' })).toHaveAttribute('href', '/portal/applications/p1')
    expect(screen.getByText('لسا ما طلع قبول')).toBeInTheDocument()
    // A paper from the agent before them is on file, but they don't open it.
    expect(screen.getByText('موجودة عند إيفرست')).toBeInTheDocument()
    expect(screen.getByText('ناقص 3 أوراق')).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: 'طلابي' })[0]).toBeInTheDocument()
  })

  it('shows the photo, every detail and the acceptance that came out', async () => {
    const file = (id: string, fileName: string, contentType: string) => ({ id, fileName, contentType, sizeBytes: 2048 })
    const accepted: PortalStudentProfile = {
      ...portalStudent,
      phone: '+90 555 111 22 33',
      applicant: { degree: 'Bachelor', gender: 'Male', fatherName: 'سامر', motherName: null },
      files: [
        { id: 'f1', kind: 'Photo', file: file('old', 'old.jpg', 'image/jpeg'), uploadedAt: '2026-12-01T09:00:00Z', byAgent: true, canRemove: false },
        { id: 'f2', kind: 'Photo', file: file('new', 'new.png', 'image/png'), uploadedAt: '2026-12-02T09:00:00Z', byAgent: true, canRemove: false },
      ],
      applications: [
        { ...row, id: 'p2', code: 'EVER-000002', university: { id: 'u2', name: 'Medipol' }, stage: 'Rejected', stageNote: 'المعدل ما بكفي' },
        {
          ...row,
          stage: 'PaymentUnderReview',
          letters: [
            { id: 'l1', kind: 'PreliminaryAcceptance', file: file('letter', 'offer.pdf', 'application/pdf'), uploadedAt: '2026-12-12T09:00:00Z', byAgent: false },
          ],
        },
      ],
    }
    mockApi({ signedIn: agent, routes: [(url) => (url.endsWith('/api/portal/students/s1') ? json(accepted) : undefined)] })
    await renderApp('/portal/students/s1')

    // The last photo is the one shown.
    expect(await screen.findByRole('img', { name: 'صورة عمر الشامي' }, slow)).toHaveAttribute('src', '/api/files/new')
    expect(screen.getByText('طلع القبول المبدئي: Bahçeşehir University')).toBeInTheDocument()
    const info = screen.getByRole('region', { name: 'معلومات الطالب' })
    for (const text of ['عمر', 'الشامي', 'بكالوريوس', 'سامر', 'ذكر']) expect(within(info).getByText(text)).toBeInTheDocument()
    const applied = screen.getByRole('region', { name: 'الطلبات المقدّمة' })
    expect(within(applied).getByRole('link', { name: 'افتح القبول' })).toHaveAttribute('href', '/api/files/letter')
    expect(within(applied).getByText('المعدل ما بكفي')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(info).getByRole('button', { name: 'تعديل المعلومات' })))
    const dialog = screen.getByRole('dialog', { name: 'تعديل الطالب' })
    expect(within(dialog).getByRole('textbox', { name: 'الاسم' })).toHaveValue('عمر')
    expect(within(dialog).getByRole('textbox', { name: 'الكنية' })).toHaveValue('الشامي')
  })

  it('takes only a picture as the photo', async () => {
    const calls: Call[] = []
    mockApi({
      signedIn: agent,
      routes: [
        (url, method, init) => {
          if (method !== 'POST' || !url.endsWith('/files')) return undefined
          calls.push({ url, method, body: body(init) })
          return json({}, 201)
        },
        (url) => (url.endsWith('/api/portal/students/s1') ? json(portalStudent) : undefined),
      ],
    })
    await renderApp('/portal/students/s1')

    const input = await screen.findByLabelText('أضف صورة', {}, slow)
    await act(async () => fireEvent.change(input, { target: { files: [new File(['%PDF'], 'me.pdf', { type: 'application/pdf' })] } }))
    expect(screen.getByRole('alert')).toHaveTextContent('الصورة لازم تكون JPG أو PNG أو WebP.')
    expect(calls).toHaveLength(0)

    await act(async () => fireEvent.change(input, { target: { files: [new File(['x'], 'me.png', { type: 'image/png' })] } }))
    await waitFor(() => expect(calls[0]).toEqual({ url: '/api/portal/students/s1/files', method: 'POST', body: { kind: 'Photo', file: 'file' } }))
  })

  it('opens a student from anywhere on their row, and shows every stage their applications are at', async () => {
    const listed = {
      id: 's1',
      code: 'STU-000001',
      fullName: 'عمر الشامي',
      passportNumber: 'N123456',
      passportCountry: 'SY',
      stages: ['Submitted', 'FinalAcceptance', 'Submitted'],
      createdAt: '2026-12-10T09:00:00Z',
      missingPapers: 0,
    }
    mockApi({
      signedIn: agent,
      routes: [
        (url) => (url.endsWith('/api/portal/students') ? json([listed]) : undefined),
        (url) => (url.endsWith('/api/portal/students/s1') ? json(portalStudent) : undefined),
      ],
    })
    const { router } = await renderApp('/portal/students')

    const cells = (await screen.findByText('عمر الشامي', {}, slow)).closest('tr')!
    expect(within(cells).getByText('قبول نهائي')).toBeInTheDocument()
    expect(within(cells).getByText('×2')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(cells).getByText('N123456')))
    await waitFor(() => expect(router.state.location.pathname).toBe('/portal/students/s1'))
  })

  it('sends back an application after missing papers', async () => {
    const calls: Call[] = []
    const missing: ApplicationDetail = {
      ...detail,
      application: { ...row, stage: 'MissingPapers', stageNote: 'كشف العلامات' },
      nextStages: [],
      canEdit: false,
      canCancel: false,
      canProcess: false,
    }
    mockApi({
      signedIn: agent,
      routes: [
        (url, method, init) => {
          if (method === 'GET' || url.includes('/auth/')) return undefined
          calls.push({ url, method, body: body(init) })
          return json(missing)
        },
        (url) => (url.endsWith('/api/portal/applications/p1') ? json(missing) : undefined),
      ],
    })
    await renderApp('/portal/applications/p1')

    expect(await screen.findByText(/ناقص: كشف العلامات/, {}, slow)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'ارفع ديكونت الدفع' })).toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'بعتّ الناقص' })))
    const dialog = screen.getByRole('dialog', { name: 'بعتّ الناقص' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ابعت للمراجعة' })))
    await waitFor(() => expect(calls[0]).toEqual({ url: '/api/portal/applications/p1/resubmit', method: 'POST', body: { note: null } }))
  })

  it('says the student certificate the agent uploaded waits for review', async () => {
    const certificate = {
      id: 'f1',
      kind: 'StudentCertificate' as const,
      file: { id: 'x1', fileName: 'belge.pdf', contentType: 'application/pdf', sizeBytes: 1200 },
      uploadedAt: '2026-12-12T09:00:00Z',
      byAgent: true,
    }
    const waiting: ApplicationDetail = {
      ...detail,
      application: { ...row, stage: 'FinalAcceptance' },
      files: [certificate],
      nextStages: [],
      canEdit: false,
      canCancel: false,
      canProcess: false,
    }
    mockApi({ signedIn: agent, routes: [(url) => (url.endsWith('/api/portal/applications/p1') ? json(waiting) : undefined)] })
    await renderApp('/portal/applications/p1')

    expect(await screen.findByText(/ناطرة مراجعة إيفرست/, {}, slow)).toBeInTheDocument()
    // A better copy can still be sent while it waits.
    expect(screen.getByRole('button', { name: 'ارفع وثيقة الطالب' })).toBeInTheDocument()
  })

  it('tells admissions that an agent certificate waits for them', async () => {
    const waiting: ApplicationDetail = {
      ...detail,
      application: { ...row, stage: 'FinalAcceptance' },
      files: [
        {
          id: 'f1',
          kind: 'StudentCertificate',
          file: { id: 'x1', fileName: 'belge.pdf', contentType: 'application/pdf', sizeBytes: 1200 },
          uploadedAt: '2026-12-12T09:00:00Z',
          byAgent: true,
        },
      ],
      nextStages: ['Completed'],
    }
    mockApi({ signedIn: staff, routes: [(url) => (url.endsWith('/api/applications/p1') ? json(waiting) : undefined)] })
    await renderApp('/applications/p1')

    expect(await screen.findByText(/الوكيل رفع وثيقة الطالب/, {}, slow)).toBeInTheDocument()
  })
})
