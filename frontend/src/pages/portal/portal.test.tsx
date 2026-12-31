import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { InstallmentRow } from '../../agents/types'
import { todayIso } from '../../lib/format'
import { agent, json, mockApi, renderApp, type Route } from '../../test/utils'

const file = { id: 'f1', fileName: 'decont.pdf', contentType: 'application/pdf', sizeBytes: 100 }

const rows: InstallmentRow[] = [
  {
    id: 'yusuf',
    studentName: 'يوسف كردي',
    universityName: 'إستنبول آيدن',
    number: 1,
    amount: { amount: 1600, currency: 'USD' },
    dueOn: '2026-10-01',
    status: 'AwaitingReceipt',
    daysOverdue: 45,
    latestReceipt: null,
  },
  {
    id: 'rahaf',
    studentName: 'رهف منصور',
    universityName: 'أوزيين',
    number: 1,
    amount: { amount: 1900, currency: 'EUR' },
    dueOn: '2026-11-01',
    status: 'Rejected',
    daysOverdue: 15,
    latestReceipt: {
      id: 'r3',
      paidOn: '2026-10-30',
      amountPaid: { amount: 1900, currency: 'EUR' },
      submittedAt: '2026-11-01T10:00:00Z',
      status: 'Rejected',
      rejectionReason: 'الصورة مو واضحة',
      reviewedAt: '2026-11-02T10:00:00Z',
      file,
    },
  },
  {
    id: 'omar',
    studentName: 'عمر الشامي',
    universityName: 'بهتشه شهير',
    number: 1,
    amount: { amount: 2100, currency: 'USD' },
    dueOn: '2026-11-05',
    status: 'PendingReview',
    daysOverdue: 0,
    latestReceipt: {
      id: 'r1',
      paidOn: '2026-11-14',
      amountPaid: { amount: 2100, currency: 'USD' },
      submittedAt: '2026-11-10T10:00:00Z',
      status: 'Pending',
      rejectionReason: null,
      reviewedAt: null,
      file,
    },
  },
  {
    // Came from another agent: the receipt was theirs, so its file isn't shown here.
    id: 'lana',
    studentName: 'لانا حداد',
    universityName: 'بهتشه شهير',
    number: 1,
    amount: { amount: 3000, currency: 'USD' },
    dueOn: '2026-09-01',
    status: 'Confirmed',
    daysOverdue: 0,
    latestReceipt: {
      id: 'r9',
      paidOn: '2026-08-30',
      amountPaid: { amount: 3000, currency: 'USD' },
      submittedAt: '2026-08-30T10:00:00Z',
      status: 'Confirmed',
      rejectionReason: null,
      reviewedAt: '2026-08-31T10:00:00Z',
      file: null,
    },
  },
]

type Upload = { url: string; fields: Record<string, string>; fileName?: string }

function portalRoutes(uploads: Upload[], uploadStatus = 201): Route[] {
  return [
    (url, method, init) => {
      if (method !== 'POST' || !(init?.body instanceof FormData)) return undefined
      const fields: Record<string, string> = {}
      let fileName: string | undefined
      init.body.forEach((value, key) => {
        if (value instanceof File) fileName = value.name
        else fields[key] = value
      })
      uploads.push({ url, fields, fileName })
      return uploadStatus === 201 ? json(rows[0], 201) : json({ title: 'x', code: 'receipt_exists' }, uploadStatus)
    },
    (url) => (url.endsWith('/portal/installments') ? json(rows) : undefined),
    (url) =>
      url.endsWith('/portal/commissions')
        ? json({
            due: [{ amount: 1150, currency: 'USD' }],
            dueCount: 3,
            paidSinceStart: [{ amount: 3200, currency: 'USD' }],
            lastPaidOn: '2026-09-01',
            lastPayment: [{ amount: 400, currency: 'USD' }],
            rows: [],
          })
        : undefined,
    (url) =>
      url.endsWith('/portal/documents')
        ? json({ documents: [], missingRequired: ['AgencyContract', 'BankDetails'] })
        : undefined,
  ]
}

const pdf = () => new File(['%PDF-1.4'], 'decont.pdf', { type: 'application/pdf' })

describe('Agent portal', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('home shows the agent numbers and links to each section', async () => {
    mockApi({ signedIn: agent, routes: portalRoutes([]) })
    await renderApp('/portal')

    expect(await screen.findByRole('heading', { name: 'أهلاً أحمد' })).toBeInTheDocument()
    expect(screen.getByText('$1,150')).toBeInTheDocument()
    expect(screen.getByText('2 بدون ديكونت')).toBeInTheDocument()
    expect(screen.getByText('ورقة ناقصة')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /دفعات طلابي.*أقساط طلابك/ })).toHaveAttribute('href', '/portal/installments')
    // The sidebar shows how many installments need a receipt.
    expect(screen.getByLabelText('2 بدون ديكونت', { selector: 'span' })).toBeInTheDocument()
  })

  it('installments show the right action for each state', async () => {
    mockApi({ signedIn: agent, routes: portalRoutes([]) })
    await renderApp('/portal/installments')

    expect(await screen.findByText('عندك قسطين استحقوا وما في إلهم ديكونت مقبول لهلأ.')).toBeInTheDocument()
    const yusuf = screen.getByText('يوسف كردي').closest('tr')!
    expect(within(yusuf).getByRole('button', { name: 'رفع ديكونت' })).toBeInTheDocument()
    const rahaf = screen.getByText('رهف منصور').closest('tr')!
    expect(within(rahaf).getByText('مرفوض: الصورة مو واضحة')).toBeInTheDocument()
    expect(within(rahaf).getByRole('button', { name: 'ارفع من جديد' })).toBeInTheDocument()
    const omar = screen.getByText('عمر الشامي').closest('tr')!
    expect(within(omar).queryByRole('button')).not.toBeInTheDocument()
    expect(within(omar).getByRole('link', { name: 'عرض' })).toBeInTheDocument()
    const lana = screen.getByText('لانا حداد').closest('tr')!
    expect(within(lana).queryByRole('link')).not.toBeInTheDocument()
    expect(within(lana).getByText('أرسله الوكيل السابق')).toBeInTheDocument()
  })

  it('uploads a receipt with the installment amount filled in', async () => {
    const uploads: Upload[] = []
    mockApi({ signedIn: agent, routes: portalRoutes(uploads) })
    await renderApp('/portal/installments')
    const row = (await screen.findByText('يوسف كردي')).closest('tr')!
    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'رفع ديكونت' })))

    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/يوسف كردي · إستنبول آيدن · \$1,600/)).toBeInTheDocument()
    expect(within(dialog).getByLabelText('المبلغ المدفوع')).toHaveValue(1600)
    expect(within(dialog).getByLabelText('العملة')).toHaveValue('USD')
    expect(within(dialog).getByLabelText('تاريخ الدفع بالبنك')).toHaveValue(todayIso())

    // No file yet: blocked on the client.
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفع الديكونت' })))
    const file = dialog.querySelector('input[type=file]')!
    expect(file).toHaveAccessibleDescription('ارفع الملف.')
    expect(uploads).toHaveLength(0)

    fireEvent.change(file, { target: { files: [pdf()] } })
    fireEvent.change(within(dialog).getByLabelText('تاريخ الدفع بالبنك'), { target: { value: '2026-11-10' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفع الديكونت' })))

    expect(uploads).toEqual([
      {
        url: '/api/portal/installments/yusuf/receipt',
        fields: { paidOn: '2026-11-10', amount: '1600', currency: 'USD' },
        fileName: 'decont.pdf',
      },
    ])
  })

  it('banner upload lets the agent pick which installment', async () => {
    const uploads: Upload[] = []
    mockApi({ signedIn: agent, routes: portalRoutes(uploads) })
    await renderApp('/portal/installments')
    const banner = await screen.findByRole('status')
    await act(async () => fireEvent.click(within(banner).getByRole('button', { name: 'رفع ديكونت' })))

    const dialog = await screen.findByRole('dialog')
    const select = within(dialog).getByLabelText('القسط')
    expect(within(select).getAllByRole('option')).toHaveLength(2) // the two needing a receipt
    fireEvent.change(select, { target: { value: 'rahaf' } })
    expect(within(dialog).getByLabelText('العملة')).toHaveValue('EUR')
    expect(within(dialog).getByLabelText('المبلغ المدفوع')).toHaveValue(1900)

    fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [pdf()] } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفع الديكونت' })))
    expect(uploads[0].url).toBe('/api/portal/installments/rahaf/receipt')
    expect(uploads[0].fields.currency).toBe('EUR')
  })

  it('lets the agent upload a receipt early for an installment not due yet', async () => {
    const uploads: Upload[] = []
    const upcoming: InstallmentRow = {
      ...rows[0],
      id: 'lana',
      studentName: 'لانا خوري',
      dueOn: '2027-03-01',
      status: 'Upcoming',
      daysOverdue: 0,
    }
    const upcomingOnly: Route = (url, method) =>
      method === 'GET' && url.endsWith('/portal/installments') ? json([upcoming]) : undefined
    mockApi({ signedIn: agent, routes: [upcomingOnly, ...portalRoutes(uploads)] })
    await renderApp('/portal/installments')

    const row = (await screen.findByText('لانا خوري')).closest('tr')!
    // Nothing is missing, so there's no banner: the row itself offers the upload.
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'دفعت بكّير؟ ارفع الديكونت' })))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/لانا خوري/)).toBeInTheDocument()
    fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [pdf()] } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفع الديكونت' })))
    expect(uploads[0].url).toBe('/api/portal/installments/lana/receipt')
  })

  it('rejects wrong files and future dates before sending', async () => {
    const uploads: Upload[] = []
    mockApi({ signedIn: agent, routes: portalRoutes(uploads) })
    await renderApp('/portal/installments')
    const row = (await screen.findByText('يوسف كردي')).closest('tr')!
    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'رفع ديكونت' })))
    const dialog = await screen.findByRole('dialog')
    const send = within(dialog).getByRole('button', { name: 'رفع الديكونت' })

    const file = dialog.querySelector('input[type=file]')!
    const paidOn = within(dialog).getByLabelText('تاريخ الدفع بالبنك')
    const amount = within(dialog).getByLabelText('المبلغ المدفوع')
    fireEvent.change(file, {
      target: { files: [new File(['x'], 'notes.txt', { type: 'text/plain' })] },
    })
    await act(async () => fireEvent.click(send))
    expect(file).toHaveAccessibleDescription(/PDF أو صورة/)
    expect(within(dialog).getByRole('alert')).toBeInTheDocument()

    fireEvent.change(file, { target: { files: [pdf()] } })
    expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument()

    // A future date is stopped (by the browser's own date limit, or our check behind it).
    fireEvent.change(paidOn, { target: { value: '2999-01-01' } })
    await act(async () => fireEvent.click(send))
    expect(paidOn).toBeInvalid()
    expect(uploads).toHaveLength(0)

    fireEvent.change(paidOn, { target: { value: '2026-11-10' } })
    fireEvent.change(amount, { target: { value: '0' } })
    await act(async () => fireEvent.click(send))
    expect(paidOn).toBeValid()
    expect(amount).toBeInvalid()
    expect(uploads).toHaveLength(0)
  })

  it('explains when the installment already has a receipt', async () => {
    mockApi({ signedIn: agent, routes: portalRoutes([], 409) })
    await renderApp('/portal/installments')
    const row = (await screen.findByText('يوسف كردي')).closest('tr')!
    await act(async () => fireEvent.click(within(row).getByRole('button', { name: 'رفع ديكونت' })))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [pdf()] } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفع الديكونت' })))
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('إله ديكونت مرفوع أو مؤكَّد')
  })

  it('documents: agent uploads bank details; contract comes from the company', async () => {
    const uploads: Upload[] = []
    mockApi({ signedIn: agent, routes: portalRoutes(uploads) })
    await renderApp('/portal/documents')

    const contract = (await screen.findByText('عقد الوكالة')).closest('.doc') as HTMLElement
    expect(within(contract).getByText('بتوصلك من الشركة')).toBeInTheDocument()
    expect(within(contract).queryByRole('button')).not.toBeInTheDocument()

    const bank = screen.getByText('معلومات الحساب البنكي').closest('.doc') as HTMLElement
    await act(async () => fireEvent.click(within(bank).getByRole('button', { name: 'رفع' })))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByLabelText('نوع الورقة')).toHaveValue('BankDetails')
    expect(within(within(dialog).getByLabelText('نوع الورقة')).queryByText('عقد الوكالة')).not.toBeInTheDocument()
    fireEvent.change(dialog.querySelector('input[type=file]')!, { target: { files: [pdf()] } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفع' })))
    expect(uploads[0]).toMatchObject({ url: '/api/portal/documents', fields: { type: 'BankDetails' } })
  })

  it('commissions show due, paid and last payment', async () => {
    mockApi({ signedIn: agent, routes: portalRoutes([]) })
    await renderApp('/portal/commissions')
    expect(await screen.findByText('$3,200')).toBeInTheDocument()
    expect(screen.getByText('$400')).toBeInTheDocument()
    expect(screen.getByText('1 أيلول 2026')).toBeInTheDocument()
    expect(screen.getByText('3 طلاب')).toBeInTheDocument()
  })

  it("doesn't show the share of a cancelled registration as owed", async () => {
    const row = { id: 'c1', studentName: 'عمر الشامي', universityName: 'بهتشه شهير', amount: { amount: 450, currency: 'USD' }, status: 'Due', paidOn: null, remaining: 450, registrationCancelled: true }
    mockApi({
      signedIn: agent,
      routes: [
        (url) =>
          url.endsWith('/portal/commissions')
            ? json({ due: [], dueCount: 0, paidSinceStart: [], lastPaidOn: null, lastPayment: [], rows: [row] })
            : undefined,
        ...portalRoutes([]),
      ],
    })
    await renderApp('/portal/commissions')
    expect((await screen.findByText('عمر الشامي')).closest('tr')!).toHaveTextContent('التسجيل ملغي')
  })
})
