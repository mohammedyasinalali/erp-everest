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

/** Someone who keeps the fees catalog, universities included. */
const keeper = { ...staff, position: 'UniversityRelationsManager' as const, permissions: ['programs.manage' as const] }

describe('Settings: universities', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('shows other staff the universities with nothing to change', async () => {
    mockApi({
      signedIn: staff,
      routes: [
        (url) =>
          url.endsWith('/api/universities')
            ? json([{ id: 'u1', name: 'Istanbul Medipol University', country: 'تركيا', city: 'إسطنبول', students: 3 }])
            : undefined,
      ],
    })
    await renderApp('/settings')
    const card = (await screen.findByRole('heading', { name: 'الجامعات' })).closest('section')!
    expect(await within(card).findByText('Istanbul Medipol University')).toBeInTheDocument()
    expect(within(card).queryByRole('button')).not.toBeInTheDocument()
  })

  it('lists universities and lets those who keep the catalog add one', async () => {
    const calls: { url: string; method: string; body: unknown }[] = []
    mockApi({
      signedIn: keeper,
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
      signedIn: keeper,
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
    lastGoodOffsiteAt: null,
    offsiteLate: true,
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

  it('shows the management when each last succeeded and warns when the restore is unproven or nothing is off the server', async () => {
    mockApi({ signedIn: admin, routes: [backups] })
    await renderApp('/settings')

    const card = (await screen.findByRole('heading', { name: 'النسخ الاحتياطي' })).closest('section')!
    const alerts = await within(card).findAllByRole('alert')
    expect(alerts.map((a) => a.textContent)).toEqual([
      'ما في اختبار استعادة ناجح من أكتر من 36 ساعة: النسخة موجودة بس ما تأكدنا إنها بترجع.',
      'ما في نسخة مشفّرة خارج السيرفر من أكتر من 36 ساعة: إذا ضاع السيرفر بتضيع النسخ معه.',
    ])
    // Neither the restore test nor the copy off the server ever succeeded.
    expect(within(card).getAllByText('ولا مرة')).toHaveLength(2)
    const row = within(card).getByText('3 of 340 uploaded files are missing').closest('tr')!
    expect(within(row).getByText('اختبار استعادة')).toBeInTheDocument()
    expect(within(row).getByText('فشلت')).toBeInTheDocument()
  })

  it('shows the copy off the server once it arrives, and says nothing when all three are fresh', async () => {
    const good = {
      ...status,
      lastGoodRestoreTestAt: '2026-11-15T23:32:00Z',
      restoreTestLate: false,
      lastGoodOffsiteAt: '2026-11-15T23:35:00Z',
      offsiteLate: false,
      recent: [
        {
          id: 'r2',
          kind: 'OffsiteCopy',
          startedAt: '2026-11-15T23:33:00Z',
          finishedAt: '2026-11-15T23:35:00Z',
          succeeded: true,
          fileName: 'db-20261115-233000.dump',
          detail: 'sent and checked: db-20261115-233000.dump.age (4.0M)',
        },
      ],
    }
    mockApi({ signedIn: admin, routes: [(url) => (url.endsWith('/api/system/backups') ? json(good) : undefined)] })
    await renderApp('/settings')

    const card = (await screen.findByRole('heading', { name: 'النسخ الاحتياطي' })).closest('section')!
    const row = (await within(card).findByText('sent and checked: db-20261115-233000.dump.age (4.0M)')).closest('tr')!
    expect(within(row).getByText('نسخة خارج السيرفر')).toBeInTheDocument()
    expect(within(row).getByText('نجحت')).toBeInTheDocument()
    expect(within(card).queryByRole('alert')).not.toBeInTheDocument()
    expect(within(card).queryByText('ولا مرة')).not.toBeInTheDocument()
    expect(within(card).getByText('آخر نسخة ناجحة خارج السيرفر')).toBeInTheDocument()
  })

  it('with no backup at all says only that, not what follows from it', async () => {
    const none = { ...status, lastGoodBackupAt: null, backupLate: true }
    mockApi({ signedIn: admin, routes: [(url) => (url.endsWith('/api/system/backups') ? json(none) : undefined)] })
    await renderApp('/settings')

    const card = (await screen.findByRole('heading', { name: 'النسخ الاحتياطي' })).closest('section')!
    expect(await within(card).findByRole('alert')).toHaveTextContent('ما في نسخة احتياطية ناجحة من أكتر من 36 ساعة. راجع السيرفر.')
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

describe('Settings: markets', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  const arab = { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı', isActive: true, isFounder: false, canAddAgents: true, agents: 12, employees: 5 }
  const founder = { ...arab, id: 'f', nameAr: 'محفظة المؤسس', nameEn: 'Founder', nameTr: 'Kurucu', isFounder: true, agents: 2, employees: 1 }
  const markets: Route = (url, method) => (method === 'GET' && url.endsWith('/api/markets') ? json([arab, founder]) : undefined)

  it('management adds a market in three languages, and hears when the name is taken', async () => {
    const calls: Call[] = []
    let taken = true
    const save: Route = (url, method, init) => {
      if (method !== 'POST' || !url.endsWith('/api/markets')) return undefined
      if (taken) return json({ code: 'duplicate_name', field: 'nameEn' }, 409)
      calls.push({ url, method, body: JSON.parse(String(init!.body)) })
      return json(arab, 201)
    }
    mockApi({ signedIn: admin, routes: [save, markets, ...routes(calls, true)] })
    await renderApp('/settings')
    const card = (await screen.findByRole('heading', { name: 'الأسواق' }, { timeout: 5000 })).closest('section')!
    const row = (await within(card).findByText('السوق العربي')).closest('tr')!
    expect(within(row).getByText('12')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(card).getByRole('button', { name: '+ أضف سوق' })))
    const dialog = screen.getByRole('dialog')
    const field = (name: string) => dialog.querySelector(`[name="${name}"]`)!
    const submit = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    fireEvent.change(field('nameAr'), { target: { value: 'السوق الأفغاني' } })
    fireEvent.change(field('nameEn'), { target: { value: 'Afghan market' } })
    await submit()
    expect(field('nameTr')).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(field('nameTr'), { target: { value: 'Afgan pazarı' } })
    await submit()
    expect(field('nameEn')).toHaveAccessibleDescription('في سوق تاني بهالاسم.')
    taken = false
    await submit()
    expect(calls).toEqual([
      { url: '/api/markets', method: 'POST', body: { nameAr: 'السوق الأفغاني', nameEn: 'Afghan market', nameTr: 'Afgan pazarı', isActive: true } },
    ])
  })

  it("closes a market, but never the founder's; the staff don't see the card", async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: [markets, ...routes(calls, true)] })
    const view = await renderApp('/settings')
    const edit = await screen.findByRole('button', { name: 'تعديل محفظة المؤسس' }, { timeout: 5000 })
    await act(async () => fireEvent.click(edit))
    expect(within(screen.getByRole('dialog')).queryByRole('checkbox')).not.toBeInTheDocument()
    await act(async () => fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'إلغاء' })))

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تعديل السوق العربي' })))
    const dialog = screen.getByRole('dialog')
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'مفتوح' }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    expect(calls[0]).toMatchObject({ url: '/api/markets/arab', method: 'PUT', body: { isActive: false } })
    view.unmount()

    mockApi({ signedIn: staff, routes: [markets, ...routes([], false)] })
    await renderApp('/settings')
    await screen.findByRole('heading', { name: 'العطل الرسمية' })
    expect(screen.queryByRole('heading', { name: 'الأسواق' })).not.toBeInTheDocument()
  })
})
