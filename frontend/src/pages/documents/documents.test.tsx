import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { DocumentDetails, DocumentItem } from '../../documents/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const rent: DocumentItem = {
  source: 'document',
  id: 'rent',
  category: 'Company',
  title: 'عقد إيجار',
  party: 'شركة العقارات',
  startsOn: '2026-03-01',
  endsOn: '2027-03-01',
  state: 'EndingSoon',
  daysLeft: 8,
}

const contract: DocumentItem = {
  ...rent,
  source: 'agent',
  id: 'ahmad',
  category: 'Agent',
  title: 'عقد وكالة',
  party: 'أحمد العلي',
  state: 'Active',
  daysLeft: 200,
}

const info: DocumentItem = {
  ...rent,
  id: 'info',
  category: 'CompanyInfo',
  title: '<b>ملف</b>',
  party: null,
  endsOn: null,
  state: 'Open',
  daysLeft: null,
}

const file = { id: 'f1', fileName: 'rent.pdf', contentType: 'application/pdf', sizeBytes: 2048 }

const details: DocumentDetails = {
  item: rent,
  partyId: null,
  agentDocumentType: null,
  file,
  uploadedBy: 'لينا خليل',
  uploadedAt: '2026-03-01T10:00:00Z',
  oldVersions: [
    { file: { ...file, id: 'f0', fileName: 'old.pdf' }, url: null, startsOn: '2025-03-01', endsOn: '2026-02-28', uploadedAt: '2025-03-01T10:00:00Z' },
  ],
  archived: false,
  archiveReason: null,
  code: 'DOC-000012',
  url: null,
  links: [],
  secret: false,
  canEdit: true,
  canArchive: true,
  canManageSecret: false,
}

type Sent = { method: string; url: string; body: FormData | Record<string, unknown> | undefined }

function documentRoutes(options: { items?: DocumentItem[]; total?: number; seen?: string[]; sent?: Sent[]; reply?: () => Response; doc?: DocumentDetails } = {}): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      const body = init?.body
      options.sent?.push({ method, url, body: body instanceof FormData ? body : body ? (JSON.parse(String(body)) as Record<string, unknown>) : undefined })
      return options.reply?.() ?? json(options.doc ?? details, method === 'POST' ? 201 : 200)
    },
    (url) => {
      if (url.includes('/api/documents/parties')) return json([{ id: 'a1', name: 'أحمد العلي' }])
      if (/\/api\/documents(\?|$)/.test(url)) {
        options.seen?.push(url)
        const items = options.items ?? [rent, contract, info]
        return json({ items, total: options.total ?? items.length, page: 1, pageSize: 24 })
      }
      if (url.includes('/api/documents/')) return json(options.doc ?? details)
      return undefined
    },
  ]
}

const query = (url: string) => new URL(url, 'http://x').searchParams
const last = (seen: string[]) => query(seen[seen.length - 1])

function chooseFile(name = 'contract.pdf', type = 'application/pdf', size = 100) {
  const picked = new File(['x'], name, { type })
  Object.defineProperty(picked, 'size', { value: size })
  const input = document.querySelector('dialog[open] input[type=file]')!
  fireEvent.change(input, { target: { files: [picked] } })
}

/** An input of the open dialog, by name: once it has a message its label no longer reads the same. */
const field = (name: string) => document.querySelector<HTMLInputElement>(`dialog[open] [name="${name}"]`)!
const submit = (name: string) => fireEvent.click(within(document.querySelector<HTMLElement>('dialog[open]')!).getByRole('button', { name }))

afterEach(() => vi.unstubAllGlobals())

describe('Documents list', () => {
  it('shows every document as a card that links to it', async () => {
    mockApi({ signedIn: admin, routes: documentRoutes() })
    await renderApp('/documents')

    const card = await screen.findByRole('link', { name: /عقد إيجار/ })
    expect(card).toHaveAttribute('href', '/documents/rent')
    expect(within(card).getByText('شركة العقارات')).toBeInTheDocument()
    expect(within(card).getByText('1 آذار 2026 – 1 آذار 2027')).toBeInTheDocument()
    expect(within(card).getByText('بينتهي بعد 8 أيام')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /عقد وكالة/ })).toHaveAttribute('href', '/documents/agent/ahmad')
    expect(screen.getByRole('status')).toHaveTextContent('3 مستندات')
  })

  it('shows titles as plain text', async () => {
    mockApi({ signedIn: admin, routes: documentRoutes() })
    await renderApp('/documents')

    const card = (await screen.findByText('<b>ملف</b>')).closest('a')!
    expect(within(card).getByText('بدون تاريخ نهاية')).toBeInTheDocument()
  })

  it('sends search and filters, and goes back to the first page', async () => {
    const seen: string[] = []
    mockApi({ signedIn: admin, routes: documentRoutes({ seen, total: 60 }) })
    await renderApp('/documents')
    await screen.findByRole('link', { name: /عقد إيجار/ })

    fireEvent.click(screen.getByRole('button', { name: 'التالي' }))
    await waitFor(() => expect(last(seen).get('page')).toBe('2'))

    fireEvent.click(screen.getByRole('button', { name: 'عقود الشركات' }))
    await waitFor(() => expect(last(seen).get('category')).toBe('Company'))
    expect(last(seen).get('page')).toBe('1')

    fireEvent.change(screen.getByLabelText('حالة المستند'), { target: { value: 'EndingSoon' } })
    await waitFor(() => expect(last(seen).get('state')).toBe('EndingSoon'))

    fireEvent.change(screen.getByRole('searchbox'), { target: { value: ' إيجار ' } })
    await waitFor(() => expect(last(seen).get('search')).toBe('إيجار'))
  })

  it('goes back to the last page when the one shown has emptied', async () => {
    const seen: string[] = []
    let total = 25
    mockApi({
      signedIn: admin,
      routes: [
        (url) => {
          if (!/\/api\/documents\?/.test(url)) return undefined
          seen.push(url)
          // Page 2 held one document, archived meanwhile: it comes back empty.
          const page = Number(query(url).get('page'))
          return json({ items: page === 1 ? [rent, contract, info] : [], total, page, pageSize: 24 })
        },
        ...documentRoutes(),
      ],
    })
    const { queryClient } = await renderApp('/documents')
    await screen.findByRole('link', { name: /عقد إيجار/ })
    total = 24
    fireEvent.click(screen.getByRole('button', { name: 'التالي' }))
    await waitFor(() => expect(last(seen).get('page')).toBe('2'))

    await waitFor(() => expect(last(seen).get('page')).toBe('1'))
    expect(await screen.findByRole('link', { name: /عقد إيجار/ })).toBeInTheDocument()
    expect(screen.queryByText('ما في مستندات')).not.toBeInTheDocument()
    expect(queryClient.isFetching()).toBe(0)
  })

  it('offers to clear the filters when nothing matches', async () => {
    const seen: string[] = []
    mockApi({ signedIn: admin, routes: documentRoutes({ seen, items: [] }) })
    await renderApp('/documents')
    fireEvent.click(await screen.findByRole('button', { name: 'عقود الجامعات' }))
    await waitFor(() => expect(last(seen).get('category')).toBe('University'))

    fireEvent.click(await screen.findByRole('button', { name: 'مسح البحث والفلاتر' }))

    await waitFor(() => expect(last(seen).get('category')).toBeNull())
  })

  it('hides employee contracts and the archive from other staff', async () => {
    mockApi({ signedIn: { ...staff, isHr: false }, routes: documentRoutes() })
    await renderApp('/documents')
    await screen.findByRole('button', { name: 'عقود الشركات' })

    expect(screen.queryByRole('button', { name: 'عقود الموظفين' })).not.toBeInTheDocument()
    expect(screen.queryByLabelText('المؤرشفة')).not.toBeInTheDocument()
  })

  it('lets an account kept for a handover read the documents and add none', async () => {
    mockApi({ signedIn: staff, routes: documentRoutes() })
    const view = await renderApp('/documents')
    expect(await screen.findByRole('button', { name: '+ رفع مستند' })).toBeInTheDocument()
    expect(screen.queryByText(/حسابك بفترة تسليم/)).not.toBeInTheDocument()
    view.unmount()

    mockApi({ signedIn: { ...staff, handoverUntil: '2026-12-31T20:59:59Z' }, routes: documentRoutes() })
    await renderApp('/documents')
    await screen.findByRole('button', { name: 'عقود الشركات' })
    expect(screen.getByText(/حسابك بفترة تسليم لحد/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ رفع مستند' })).not.toBeInTheDocument()
  })

  it('shows employee contracts to human resources and the archive to admins', async () => {
    const seen: string[] = []
    mockApi({ signedIn: { ...admin, isHr: true }, routes: documentRoutes({ seen }) })
    await renderApp('/documents')

    expect(await screen.findByRole('button', { name: 'عقود الموظفين' })).toBeInTheDocument()
    fireEvent.click(screen.getByLabelText('المؤرشفة'))
    await waitFor(() => expect(last(seen).get('archived')).toBe('true'))
  })
})

describe('Uploading a document', () => {
  async function openForm(sent: Sent[] = [], reply?: () => Response) {
    mockApi({ signedIn: { ...admin, isHr: true }, routes: documentRoutes({ sent, reply }) })
    const view = await renderApp('/documents')
    fireEvent.click(await screen.findByRole('button', { name: /رفع مستند/ }))
    return view
  }

  const fill = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })

  it('says under every field what is missing or wrong, all at once', async () => {
    const sent: Sent[] = []
    await openForm(sent)
    fill('النوع', 'Company')
    submit('رفع')

    expect(field('partyName')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(field('startsOn')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(field('endsOn')).toHaveAccessibleDescription(/حدد تاريخ النهاية/)
    expect(field('file')).toHaveAccessibleDescription('ارفع الملف.')
    // The name writes itself from the type, the party and the date, so it is never asked for.
    expect(field('title')).toBeValid()
    expect(screen.getByRole('alert')).toHaveTextContent('صلّح هالحقول: الطرف، تاريخ البداية، تاريخ النهاية')

    fireEvent.change(field('partyName'), { target: { value: 'شركة' } })
    fireEvent.change(field('startsOn'), { target: { value: '2026-11-20' } })
    fireEvent.change(field('endsOn'), { target: { value: '2026-11-19' } })
    chooseFile('a.exe', 'application/x-msdownload')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    submit('رفع')
    expect(field('endsOn')).toHaveAccessibleDescription('لازم يكون 20 تشرين الثاني 2026 أو بعده.')
    expect(field('file')).toHaveAccessibleDescription(/PDF أو صورة/)
    expect(field('partyName')).toBeValid()

    // Without an end date there is nothing left to say about it.
    fireEvent.click(screen.getByLabelText('ما إله تاريخ نهاية'))
    expect(field('endsOn')).toBeValid()
    chooseFile('big.pdf', 'application/pdf', 10 * 1024 * 1024 + 1)
    submit('رفع')
    expect(field('file')).toHaveAccessibleDescription(/أكبر من 10MB/)
    expect(sent).toHaveLength(0)
  })

  it('sends the document and opens it', async () => {
    const sent: Sent[] = []
    const { router } = await openForm(sent)
    fill('النوع', 'Company')
    fill('اسم المستند', ' عقد إيجار ')
    fill('الطرف', 'شركة العقارات')
    fill('تاريخ البداية', '2026-11-20')
    fireEvent.click(screen.getByLabelText('ما إله تاريخ نهاية'))
    chooseFile()
    submit('رفع')

    await waitFor(() => expect(router.state.location.pathname).toBe('/documents/rent'))
    const form = sent[0].body as FormData
    expect(Object.fromEntries([...form.entries()].filter(([k]) => k !== 'file'))).toEqual({
      category: 'Company',
      title: 'عقد إيجار',
      partyName: 'شركة العقارات',
      startsOn: '2026-11-20',
    })
  })

  it('asks for contract dates only for an agency contract', async () => {
    await openForm()
    fill('النوع', 'Agent')
    await screen.findByRole('option', { name: 'أحمد العلي' })

    fill('نوع الورقة', 'IdentityDocument')
    expect(screen.queryByLabelText('تاريخ البداية')).not.toBeInTheDocument()
    fill('نوع الورقة', 'AgencyContract')
    expect(screen.getByLabelText('تاريخ البداية')).toBeInTheDocument()
  })

  it("offers an agent's papers only to those who manage agents", async () => {
    mockApi({ signedIn: staff, routes: documentRoutes() })
    await renderApp('/documents')
    fireEvent.click(await screen.findByRole('button', { name: /رفع مستند/ }))

    const type = screen.getByLabelText('النوع')
    expect(within(type).queryByRole('option', { name: 'عقود وأوراق الوكلاء' })).not.toBeInTheDocument()
    // The form opens on the first kind they may file.
    expect(type).toHaveValue('University')
    expect(screen.queryByLabelText('نوع الورقة')).not.toBeInTheDocument()
  })

  it('has no party for company information', async () => {
    await openForm()
    fill('النوع', 'CompanyInfo')
    expect(screen.queryByLabelText('الطرف')).not.toBeInTheDocument()
  })

  it('says when the server refuses the file', async () => {
    await openForm([], () => json({ errors: { file: ['bad'] } }, 400))
    fill('النوع', 'CompanyInfo')
    fill('اسم المستند', 'ملف')
    fill('تاريخ البداية', '2026-11-20')
    fireEvent.click(screen.getByLabelText('ما إله تاريخ نهاية'))
    chooseFile()
    submit('رفع')

    await waitFor(() => expect(field('file')).toHaveAccessibleDescription(/محتوى الملف/))
  })
})

describe('Document page', () => {
  it('shows dates, state, file, uploader and old versions', async () => {
    mockApi({ signedIn: admin, routes: documentRoutes() })
    await renderApp('/documents/rent')

    expect(await screen.findByRole('heading', { level: 1, name: 'عقد إيجار' })).toBeInTheDocument()
    expect(screen.getByText('1 آذار 2027')).toBeInTheDocument()
    expect(screen.getByText('بينتهي بعد 8 أيام')).toBeInTheDocument()
    expect(screen.getByText('لينا خليل')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'تحميل' })).toHaveAttribute('href', '/api/files/f1?download=true')
    const old = screen.getByRole('heading', { name: 'النسخ القديمة' }).closest('section')!
    expect(within(old).getByText('old.pdf')).toBeInTheDocument()
    expect(within(old).getByText('1 آذار 2025 – 28 شباط 2026')).toBeInTheDocument()
  })

  it('says when the uploader is unknown and there are no old versions', async () => {
    mockApi({ signedIn: admin, routes: documentRoutes({ doc: { ...details, uploadedBy: null, oldVersions: [] } }) })
    await renderApp('/documents/rent')

    expect(await screen.findByText('غير معروف')).toBeInTheDocument()
    expect(screen.getByText('ما في نسخ قديمة')).toBeInTheDocument()
  })

  it('uploads a new version', async () => {
    const sent: Sent[] = []
    mockApi({ signedIn: staff, routes: documentRoutes({ sent }) })
    await renderApp('/documents/rent')
    fireEvent.click(await screen.findByRole('button', { name: 'رفع نسخة جديدة' }))
    fireEvent.change(screen.getByLabelText('تاريخ البداية'), { target: { value: '2027-03-02' } })
    fireEvent.change(screen.getByLabelText('تاريخ النهاية'), { target: { value: '2028-03-01' } })
    chooseFile()
    submit('رفع')

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].url).toContain('/api/documents/rent/versions')
    expect((sent[0].body as FormData).get('endsOn')).toBe('2028-03-01')
    await waitFor(() => expect(document.querySelector('dialog[open]')).toBeNull())
  })

  it.each([
    ['version_exists', 'حدا تاني رفع نسخة'],
    ['document_archived', 'حدا تاني أرشف هالمستند'],
  ])('explains the conflict %s', async (code, text) => {
    mockApi({ signedIn: staff, routes: documentRoutes({ reply: () => json({ code }, 409) }) })
    await renderApp('/documents/rent')
    fireEvent.click(await screen.findByRole('button', { name: 'رفع نسخة جديدة' }))
    fireEvent.change(screen.getByLabelText('تاريخ البداية'), { target: { value: '2027-03-02' } })
    fireEvent.click(screen.getByLabelText('ما إله تاريخ نهاية'))
    chooseFile()
    submit('رفع')

    expect(await screen.findByRole('alert')).toHaveTextContent(text)
  })

  it('corrects the title and dates', async () => {
    const sent: Sent[] = []
    mockApi({ signedIn: staff, routes: documentRoutes({ sent }) })
    await renderApp('/documents/rent')
    fireEvent.click(await screen.findByRole('button', { name: 'تعديل' }))
    expect(screen.getByLabelText('تاريخ النهاية')).toHaveValue('2027-03-01')
    fireEvent.change(screen.getByLabelText('اسم المستند'), { target: { value: 'عقد المكتب' } })
    submit('حفظ')

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0]).toMatchObject({
      method: 'PUT',
      body: { fileId: 'f1', title: 'عقد المكتب', startsOn: '2026-03-01', endsOn: '2027-03-01' },
    })
  })

  it('lets admins archive with a reason', async () => {
    const sent: Sent[] = []
    mockApi({ signedIn: admin, routes: documentRoutes({ sent, reply: () => new Response(null, { status: 204 }) }) })
    await renderApp('/documents/rent')
    fireEvent.click(await screen.findByRole('button', { name: 'أرشفة' }))
    submit('أرشفة')
    expect(field('reason')).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(field('reason'), { target: { value: 'رُفع بالغلط' } })
    submit('أرشفة')

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].url).toContain('/api/documents/rent/archive')
    expect(sent[0].body).toEqual({ reason: 'رُفع بالغلط' })
  })

  it('says so when someone else archived the document meanwhile, with a way back', async () => {
    // Staff can't see archived documents, so the API answers 404.
    mockApi({ signedIn: staff, routes: documentRoutes({ reply: () => json({ title: 'Not Found' }, 404) }) })
    const { router } = await renderApp('/documents/rent')
    fireEvent.click(await screen.findByRole('button', { name: 'تعديل' }))
    submit('حفظ')
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('حدا تاني أرشف هالمستند')
    await act(async () => fireEvent.click(within(alert).getByRole('link', { name: 'رجوع للمستندات' })))
    await waitFor(() => expect(router.state.location.pathname).toBe('/documents'))
  })

  it('tells an admin the document was already archived', async () => {
    mockApi({ signedIn: admin, routes: documentRoutes({ reply: () => json({ title: 'x', code: 'document_archived' }, 409) }) })
    await renderApp('/documents/rent')
    fireEvent.click(await screen.findByRole('button', { name: 'أرشفة' }))
    fireEvent.change(screen.getByLabelText('السبب'), { target: { value: 'قديم' } })
    submit('أرشفة')
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('حدا تاني أرشف هالمستند')
    expect(within(alert).getByRole('link', { name: 'رجوع للمستندات' })).toHaveAttribute('href', '/documents')
  })

  it('offers only restore on an archived document', async () => {
    const sent: Sent[] = []
    mockApi({
      signedIn: admin,
      routes: documentRoutes({ sent, doc: { ...details, archived: true, archiveReason: 'رُفع بالغلط' }, reply: () => new Response(null, { status: 204 }) }),
    })
    await renderApp('/documents/rent')
    expect(await screen.findByText(/رُفع بالغلط/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'رفع نسخة جديدة' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'تعديل' })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'استرجاع' })))
    await waitFor(() => expect(sent[0].url).toContain('/api/documents/rent/restore'))
  })

  it('keeps archiving away from staff', async () => {
    mockApi({ signedIn: staff, routes: documentRoutes({ doc: { ...details, canArchive: false } }) })
    await renderApp('/documents/rent')
    await screen.findByRole('button', { name: 'رفع نسخة جديدة' })
    expect(screen.queryByRole('button', { name: 'أرشفة' })).not.toBeInTheDocument()
  })

  it('renews an agent paper through the agent, without edit or archive', async () => {
    const sent: Sent[] = []
    const paper: DocumentDetails = { ...details, item: contract, partyId: 'a1', agentDocumentType: 'AgencyContract' }
    const renewed: DocumentDetails = { ...paper, item: { ...contract, id: 'ahmad2', title: 'عقد 2027' } }
    mockApi({
      signedIn: admin,
      routes: documentRoutes({ sent, doc: paper, reply: () => json(renewed, 201) }),
    })
    const { router } = await renderApp('/documents/agent/ahmad')
    fireEvent.click(await screen.findByRole('button', { name: 'رفع نسخة جديدة' }))
    expect(screen.queryByRole('button', { name: 'تعديل' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'أرشفة' })).not.toBeInTheDocument()
    expect(screen.getByLabelText('اسم المستند')).toHaveValue('عقد وكالة')
    fireEvent.change(screen.getByLabelText('اسم المستند'), { target: { value: 'عقد 2027' } })
    fireEvent.change(screen.getByLabelText('تاريخ البداية'), { target: { value: '2027-03-02' } })
    fireEvent.click(screen.getByLabelText('ما إله تاريخ نهاية'))
    chooseFile()
    submit('رفع')

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].url).toMatch(/\/api\/documents$/)
    expect(Object.fromEntries([...(sent[0].body as FormData).entries()].filter(([k]) => k !== 'file'))).toEqual({
      category: 'Agent',
      agentDocumentType: 'AgencyContract',
      title: 'عقد 2027',
      partyId: 'a1',
      startsOn: '2027-03-02',
    })
    await waitFor(() => expect(router.state.location.pathname).toBe('/documents/agent/ahmad2'))
  })

  it("shows an agent's paper without a way to renew it to someone who doesn't manage agents", async () => {
    const paper: DocumentDetails = { ...details, item: contract, partyId: 'a1', agentDocumentType: 'AgencyContract', canEdit: false }
    mockApi({ signedIn: staff, routes: documentRoutes({ doc: paper }) })
    await renderApp('/documents/agent/ahmad')

    expect(await screen.findByRole('heading', { name: 'عقد وكالة' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'رفع نسخة جديدة' })).not.toBeInTheDocument()
  })

  it('shows a message when the document is not there', async () => {
    mockApi({ signedIn: staff, routes: [(url) => (url.includes('/api/documents/') ? json({}, 404) : undefined)] })
    await renderApp('/documents/nope')
    expect(await screen.findByText('المستند مو موجود')).toBeInTheDocument()
  })
})

describe('Signing out', () => {
  it('forgets what the previous user could see', async () => {
    let signedOut = false
    mockApi({
      signedIn: { ...admin, isHr: true },
      loginResult: { ...staff, isHr: false },
      routes: [
        (url) => {
          if (url.endsWith('/auth/logout')) signedOut = true
          return undefined
        },
        (url) => (signedOut && url.includes('/api/documents') ? json({}, 500) : undefined),
        ...documentRoutes({ items: [{ ...rent, category: 'Employee', title: 'عقد موظف سري' }] }),
      ],
    })
    const { router } = await renderApp('/documents')
    await screen.findByText('عقد موظف سري')

    fireEvent.click(screen.getByRole('button', { name: 'خروج' }))
    fireEvent.change(await screen.findByLabelText('الإيميل'), { target: { value: 'sara@everest.local' } })
    fireEvent.change(screen.getByLabelText('كلمة السر'), { target: { value: 'secret-pass-1' } })
    await act(async () => fireEvent.submit(screen.getByLabelText('كلمة السر').closest('form')!))
    await act(() => router.navigate('/documents'))

    expect(await screen.findByText(/ما قدرنا نجيب البيانات/)).toBeInTheDocument()
    expect(screen.queryByText('عقد موظف سري')).not.toBeInTheDocument()
  })
})

describe('Links, cloud versions and the secret archive (R10-01, R10-02)', () => {
  const fill = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
  const receipt: DocumentDetails = {
    ...details,
    item: { ...rent, category: 'Receipt', title: 'إيصال دفعة جماعية', party: null },
    links: [{ id: 'l1', kind: 'Student', targetId: 's1', code: 'STU-0001', name: 'ليلى حسن' }],
  }

  it('names the document by itself and keeps it at a cloud link, secret for the CEO', async () => {
    const sent: Sent[] = []
    mockApi({ signedIn: admin, routes: documentRoutes({ sent }) })
    await renderApp('/documents')
    fireEvent.click(await screen.findByRole('button', { name: /رفع مستند/ }))
    fill('النوع', 'Receipt')
    fill('تاريخ البداية', '2026-11-20')
    fireEvent.click(screen.getByLabelText('ما إله تاريخ نهاية'))
    // A phone can photograph the paper instead of picking a file.
    expect(document.querySelector('dialog[open] input[capture]')).not.toBeNull()

    fireEvent.click(screen.getByLabelText(/محفوظ برابط سحابي/))
    expect(document.querySelector('dialog[open] input[type=file]')).toBeNull()
    fill('الرابط', 'drive.example.com/x')
    submit('رفع')
    expect(field('url')).toHaveAccessibleDescription('الرابط لازم يبلش بـ https://')
    fireEvent.change(field('url'), { target: { value: 'https://drive.example.com/x' } })
    fireEvent.click(screen.getByLabelText(/بالأرشيف السري/))
    submit('رفع')

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(Object.fromEntries((sent[0].body as FormData).entries())).toEqual({
      category: 'Receipt',
      title: 'إيصالات وإثباتات · 20 تشرين الثاني 2026',
      secret: 'true',
      startsOn: '2026-11-20',
      url: 'https://drive.example.com/x',
    })
  })

  it('does not offer the secret archive to anyone but the CEO', async () => {
    mockApi({ signedIn: { ...admin, position: 'Deputy' }, routes: documentRoutes() })
    await renderApp('/documents')
    fireEvent.click(await screen.findByRole('button', { name: /رفع مستند/ }))
    fill('النوع', 'Receipt')
    expect(screen.queryByLabelText(/بالأرشيف السري/)).not.toBeInTheDocument()
  })

  it('links one receipt to many students by their codes, and says which codes are wrong', async () => {
    const sent: Sent[] = []
    let reply: () => Response = () => json({ title: 'x', code: 'unknown_codes', codes: ['NOPE-1'] }, 409)
    mockApi({ signedIn: staff, routes: documentRoutes({ sent, doc: receipt, reply: () => reply() }) })
    await renderApp('/documents/rent')

    const card = (await screen.findByRole('heading', { name: 'مرتبط بطالب واحد' })).closest('section')!
    expect(within(card).getByRole('link', { name: 'ليلى حسن' })).toHaveAttribute('href', '/students/s1')
    expect(screen.getByText('DOC-000012')).toBeInTheDocument()

    fireEvent.click(within(card).getByRole('button', { name: '+ ربط طلاب' }))
    submit('ربط')
    expect(field('codes')).toHaveAccessibleDescription('اكتب كود طالب واحد عالأقل.')
    fireEvent.change(field('codes'), { target: { value: 'STU-0002\nSTU-0003, NOPE-1  STU-0002' } })
    submit('ربط 3 طلاب')
    await waitFor(() => expect(field('codes')).toHaveAccessibleDescription('ما انربط شي: هالأكواد ما إلها طلاب: NOPE-1'))
    expect(sent[0]).toMatchObject({ url: '/api/documents/rent/links', body: { codes: ['STU-0002', 'STU-0003', 'NOPE-1'] } })

    reply = () => json(receipt)
    fireEvent.change(field('codes'), { target: { value: 'STU-0002' } })
    submit('ربط طالب واحد')
    await waitFor(() => expect(sent).toHaveLength(2))

    fireEvent.click(within(card).getByRole('button', { name: 'فك ربط ليلى حسن' }))
    await waitFor(() => expect(sent[2]).toMatchObject({ method: 'DELETE', url: '/api/documents/rent/links/l1' }))
    expect(screen.queryByRole('heading', { name: 'الأرشيف السري' })).not.toBeInTheDocument()
  })

  it('lets the CEO open one secret document for one person until a day, and end it', async () => {
    const sent: Sent[] = []
    const secret: DocumentDetails = { ...receipt, secret: true, canManageSecret: true }
    const grant = {
      id: 'g1',
      user: { id: 'u-dep', name: 'النائب' },
      grantedAt: '2026-11-16T09:00:00Z',
      endsAt: '2026-11-20T20:59:59Z',
      reason: 'مراجعة',
      inForce: true,
      revokedAt: null,
    }
    mockApi({
      signedIn: admin,
      routes: [
        (url, method) => (method === 'GET' && url.endsWith('/grants') ? json([grant]) : undefined),
        (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: 'u-dep', name: 'النائب' }]) : undefined),
        ...documentRoutes({ sent, doc: secret, reply: () => json([grant]) }),
      ],
    })
    await renderApp('/documents/rent')

    const card = (await screen.findByRole('heading', { name: 'الأرشيف السري' })).closest('section')!
    expect(screen.getByText('سري')).toBeInTheDocument()
    expect(await within(card).findByText('مراجعة')).toBeInTheDocument()

    fireEvent.click(within(card).getByRole('button', { name: '+ فتحه لشخص' }))
    submit('افتحه')
    expect(field('userId')).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(field('endsAt')).toHaveAccessibleDescription('هالحقل لازم.')
    await screen.findByRole('option', { name: 'النائب' })
    fireEvent.change(field('userId'), { target: { value: 'u-dep' } })
    fireEvent.change(field('endsAt'), { target: { value: '2026-12-25' } })
    submit('افتحه')
    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0]).toMatchObject({
      url: '/api/documents/rent/grants',
      body: { userId: 'u-dep', endsAt: '2026-12-25T20:59:59.000Z', reason: null },
    })

    fireEvent.click(within(card).getByRole('button', { name: 'إنهاء وصول النائب' }))
    await waitFor(() => expect(sent[1]).toMatchObject({ url: '/api/documents/grants/g1/revoke' }))
    fireEvent.click(within(card).getByRole('button', { name: 'طلّعه من الأرشيف السري' }))
    await waitFor(() => expect(sent[2]).toMatchObject({ url: '/api/documents/rent/secret', body: { secret: false } }))
  })

  it('shows a document opened by a grant as read only, and a cloud version as a link', async () => {
    const shared: DocumentDetails = {
      ...receipt,
      file: null,
      url: 'https://drive.example.com/x',
      secret: true,
      canEdit: false,
      canArchive: false,
    }
    mockApi({ signedIn: { ...admin, position: 'Deputy' }, routes: documentRoutes({ doc: shared }) })
    await renderApp('/documents/rent')

    expect(await screen.findByRole('link', { name: 'فتح الرابط' })).toHaveAttribute('href', 'https://drive.example.com/x')
    for (const name of ['تعديل', 'أرشفة', 'رفع نسخة جديدة', '+ ربط طلاب', 'فك ربط ليلى حسن']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument()
    }
    expect(screen.queryByRole('heading', { name: 'الأرشيف السري' })).not.toBeInTheDocument()
  })
})
