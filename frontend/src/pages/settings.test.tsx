import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, json, mockApi, renderApp, staff, type Route } from '../test/utils'

const calendar = (canEdit: boolean) => ({
  weekendDays: ['Saturday', 'Sunday'],
  holidays: [{ id: 'h1', name: 'عيد الجمهورية', startsOn: '2026-10-29', endsOn: '2026-10-29' }],
  canEdit,
})

type Call = { url: string; method: string; body: unknown }

function routes(calls: Call[], canEdit: boolean): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return method === 'POST' ? json({ id: 'h2', name: 'x', startsOn: '2027-03-20', endsOn: '2027-03-22' }, 201) : new Response(null, { status: 204 })
    },
    (url) => (url.endsWith('/api/calendar') ? json(calendar(canEdit)) : undefined),
  ]
}

describe('Settings: work calendar', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lets HR (and admins) change the weekly days off', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, true) })
    await renderApp('/settings')

    const days = await screen.findByRole('group', { name: 'العطلة الأسبوعية' })
    expect(within(days).getByRole('button', { name: 'السبت' })).toHaveAttribute('aria-pressed', 'true')
    // The company logo card has its own save button.
    const save = within(days.closest('section')!).getByRole('button', { name: 'حفظ' })
    expect(save).toBeDisabled()

    await act(async () => fireEvent.click(within(days).getByRole('button', { name: 'الأحد' })))
    await act(async () => fireEvent.click(within(days).getByRole('button', { name: 'الجمعة' })))
    await act(async () => fireEvent.click(save))
    expect(calls).toContainEqual({ url: '/api/calendar/weekend', method: 'PUT', body: { weekendDays: ['Saturday', 'Friday'] } })
  })

  it('adds and deletes public holidays', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, true) })
    await renderApp('/settings')
    const card = (await screen.findByRole('heading', { name: 'العطل الرسمية' })).closest('section')!
    expect(within(card).getByText('عيد الجمهورية')).toBeInTheDocument()

    fireEvent.change(within(card).getByLabelText('المناسبة'), { target: { value: 'عيد الفطر' } })
    fireEvent.change(within(card).getByLabelText('من'), { target: { value: '2027-03-20' } })
    fireEvent.change(within(card).getByLabelText('لحد'), { target: { value: '2027-03-22' } })
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: '+ إضافة' })))
    expect(calls).toContainEqual({
      url: '/api/calendar/holidays',
      method: 'POST',
      body: { name: 'عيد الفطر', startsOn: '2027-03-20', endsOn: '2027-03-22' },
    })

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'حذف عيد الجمهورية' })))
    expect(calls).toContainEqual({ url: '/api/calendar/holidays/h1', method: 'DELETE', body: undefined })
  })

  it('says what is wrong with a holiday under its fields', async () => {
    const tooLong: Route = (url, method) =>
      method === 'POST' && url.endsWith('/calendar/holidays') ? json({ errors: { endsOn: ['Too long'] } }, 400) : undefined
    mockApi({ signedIn: admin, routes: [tooLong, ...routes([], true)] })
    await renderApp('/settings')
    const card = (await screen.findByRole('heading', { name: 'العطل الرسمية' })).closest('section')!
    const field = (name: string) => card.querySelector(`[name="${name}"]`)!
    const add = () => act(async () => fireEvent.click(within(card).getByRole('button', { name: '+ إضافة' })))

    await add()
    expect(field('name')).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(field('name'), { target: { value: 'عيد' } })
    fireEvent.change(field('startsOn'), { target: { value: '2027-03-01' } })
    fireEvent.change(field('endsOn'), { target: { value: '2027-05-01' } })
    await add()
    expect(field('endsOn')).toHaveAccessibleDescription(/والعطلة أقل من شهر/)
  })

  it('shows other staff the weekend with nothing to change', async () => {
    mockApi({ signedIn: staff, routes: routes([], false) })
    await renderApp('/settings')
    await screen.findByRole('heading', { name: 'العطلة الأسبوعية' })
    expect(screen.queryByRole('group', { name: 'العطلة الأسبوعية' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'الجمعة' })).not.toBeInTheDocument()
    expect(screen.getByText('السبت والأحد')).toBeInTheDocument()
    expect(screen.queryByRole('note')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'حفظ' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ إضافة' })).not.toBeInTheDocument()
  })
})

describe('Settings: universities', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists universities and lets staff add one', async () => {
    const calls: { url: string; method: string; body: unknown }[] = []
    mockApi({
      signedIn: staff,
      routes: [
        (url, method, init) => {
          if (method !== 'POST' || !url.endsWith('/api/universities')) return undefined
          calls.push({ url, method, body: JSON.parse(String(init!.body)) })
          return json({ id: 'u2', name: 'Özyeğin University', country: 'تركيا', city: null, students: 0 }, 201)
        },
        (url) =>
          url.endsWith('/api/universities')
            ? json([{ id: 'u1', name: 'Istanbul Medipol University', country: 'تركيا', city: 'إسطنبول', students: 3 }])
            : undefined,
      ],
    })
    await renderApp('/settings')
    const card = (await screen.findByRole('heading', { name: 'الجامعات' })).closest('section')!
    expect(await within(card).findByText('Istanbul Medipol University')).toBeInTheDocument()
    expect(within(card).getByText('إسطنبول، تركيا')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: '+ إضافة جامعة' })))
    const dialog = screen.getByRole('dialog', { name: 'إضافة جامعة' })
    fireEvent.change(within(dialog).getByLabelText('الجامعة'), { target: { value: 'Özyeğin University' } })
    fireEvent.change(within(dialog).getByLabelText('البلد'), { target: { value: 'تركيا' } })
    // R03-03: the days the university protects the first source of an application.
    const protection = within(dialog).getByLabelText(/^مدة حماية أول مصدر/)
    fireEvent.change(protection, { target: { value: '45' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls).toEqual([
      { url: '/api/universities', method: 'POST', body: { name: 'Özyeğin University', country: 'تركيا', city: null, protectionDays: 45 } },
    ])
  })
})

describe('Settings: university logo', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('university dialog uploads a logo', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:logo')
    const calls: { url: string; method: string }[] = []
    mockApi({
      signedIn: staff,
      routes: [
        (url, method) => {
          if (method === 'GET') return undefined
          calls.push({ url, method })
          return url.endsWith('/logo') ? new Response(null, { status: 204 }) : json({ id: 'u1', name: 'Medipol', country: 'تركيا', city: null, students: 3, hasLogo: false })
        },
        (url) => (url.endsWith('/api/universities') ? json([{ id: 'u1', name: 'Medipol', country: 'تركيا', city: null, students: 3, hasLogo: false }]) : undefined),
      ],
    })
    await renderApp('/settings')
    const card = (await screen.findByRole('heading', { name: 'الجامعات' })).closest('section')!
    const edit = await within(card).findByRole('button', { name: 'تعديل Medipol' })
    await act(async () => fireEvent.click(edit))
    const dialog = screen.getByRole('dialog', { name: 'تعديل الجامعة' })
    fireEvent.change(within(dialog).getByLabelText('اللوغو'), { target: { files: [new File(['png'], 'u.png', { type: 'image/png' })] } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() => expect(calls.map((c) => `${c.method} ${c.url}`)).toEqual(['PUT /api/universities/u1', 'PUT /api/universities/u1/logo']))
  })
})

describe('Settings: backups (R10-04)', () => {
  afterEach(() => vi.unstubAllGlobals())

  const status = {
    lastGoodBackupAt: '2026-11-15T23:30:00Z',
    lastGoodRestoreTestAt: null,
    backupLate: false,
    restoreTestLate: true,
    recent: [
      {
        id: 'r1',
        kind: 'RestoreTest',
        startedAt: '2026-11-15T23:31:00Z',
        finishedAt: '2026-11-15T23:32:00Z',
        succeeded: false,
        fileName: 'db-20261115-233000.dump',
        detail: '3 of 340 uploaded files are missing',
      },
    ],
  }
  const backups: Route = (url) => (url.endsWith('/api/system/backups') ? json(status) : undefined)

  it('shows the management when each last succeeded and warns when the restore is unproven', async () => {
    mockApi({ signedIn: admin, routes: [backups] })
    await renderApp('/settings')

    const card = (await screen.findByRole('heading', { name: 'النسخ الاحتياطي' })).closest('section')!
    expect(await within(card).findByRole('alert')).toHaveTextContent('ما في اختبار استعادة ناجح من أكتر من 36 ساعة')
    expect(within(card).getByText('ولا مرة')).toBeInTheDocument()
    const row = within(card).getByText('3 of 340 uploaded files are missing').closest('tr')!
    expect(within(row).getByText('اختبار استعادة')).toBeInTheDocument()
    expect(within(row).getByText('فشلت')).toBeInTheDocument()
  })

  it('is not shown to staff', async () => {
    const fetchMock = mockApi({ signedIn: staff, routes: [backups] })
    await renderApp('/settings')
    await screen.findByRole('heading', { name: 'الإعدادات' })
    expect(screen.queryByRole('heading', { name: 'النسخ الاحتياطي' })).not.toBeInTheDocument()
    expect(fetchMock.mock.calls.some(([u]) => String(u).includes('/system/backups'))).toBe(false)
  })
})

describe('Settings: company logo', () => {
  const { createObjectURL, revokeObjectURL } = URL
  afterEach(() => {
    vi.unstubAllGlobals()
    URL.createObjectURL = createObjectURL
    URL.revokeObjectURL = revokeObjectURL
  })

  it('lets management upload the logo, which then shows in the menu and on the browser tab', async () => {
    const icon = Object.assign(document.createElement('link'), { rel: 'icon', href: '/favicon.svg' })
    document.head.append(icon)
    URL.createObjectURL = vi.fn(() => 'blob:company-logo')
    URL.revokeObjectURL = vi.fn()
    let uploaded = false
    const calls: Call[] = []
    const logo: Route = (url, method, init) => {
      if (!url.endsWith('/api/company/logo')) return undefined
      if (method === 'PUT') {
        uploaded = true
        calls.push({ url, method, body: (init!.body as FormData).get('file') })
        return new Response(null, { status: 204 })
      }
      return uploaded ? new Response('png', { headers: { 'Content-Type': 'image/png' } }) : json({}, 404)
    }
    mockApi({ signedIn: admin, routes: [logo] })
    await renderApp('/settings')

    const card = (await screen.findByRole('heading', { name: 'لوغو الشركة' })).closest('section')!
    const save = within(card).getByRole('button', { name: 'حفظ' })
    expect(save).toBeDisabled()
    expect(document.querySelector('aside img')).toBeNull()

    const file = new File(['png'], 'everest.png', { type: 'image/png' })
    await act(async () => fireEvent.change(within(card).getByLabelText('اللوغو'), { target: { files: [file] } }))
    await act(async () => fireEvent.click(save))

    expect(calls).toEqual([{ url: '/api/company/logo', method: 'PUT', body: file }])
    expect(await within(card).findByRole('status')).toHaveTextContent('انحفظ')
    await waitFor(() => expect(document.querySelector('aside img')).toHaveAttribute('src', 'blob:company-logo'))
    expect(icon.getAttribute('href')).toBe('blob:company-logo')
    icon.remove()
  })

  it('is not shown to staff', async () => {
    mockApi({ signedIn: staff })
    await renderApp('/settings')
    await screen.findByRole('heading', { name: 'الإعدادات' })
    expect(screen.queryByRole('heading', { name: 'لوغو الشركة' })).not.toBeInTheDocument()
  })
})
