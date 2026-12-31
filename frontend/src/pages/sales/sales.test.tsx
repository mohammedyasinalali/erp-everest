import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import i18n from '../../i18n'
import { messageText } from '../../notifications/text'
import type { LeadDetail, LeadsPage } from '../../sales/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const consultant: CurrentUser = { ...staff, position: 'SalesConsultant', permissions: ['leads.manage'] }

const page: LeadsPage = {
  items: [
    {
      id: 'l1',
      fullName: 'سارة الحلبي',
      phone: '+90 555 111 22 33',
      source: 'Broadcast',
      status: 'Negotiating',
      interest: 'طب',
      followUpOn: '2026-01-01',
      consultant: { id: 'u1', name: 'رنا' },
      isAttributed: false,
      offerStatus: 'PendingApproval',
      createdAt: '2026-11-10T10:00:00Z',
      offerExpired: true,
    },
  ],
  total: 1,
  page: 1,
  pageSize: 50,
  followUpsDue: 1,
  offersPending: 1,
}

const lead: LeadDetail = {
  id: 'l1',
  fullName: 'سارة الحلبي',
  phone: '+90 555 111 22 33',
  source: 'Referral',
  status: 'Negotiating',
  interest: 'طب',
  followUpOn: '2026-11-25',
  consultant: { id: 'u1', name: 'رنا' },
  broadcastRef: null,
  referrerName: 'أبو سامر',
  referrerStudent: null,
  isAttributed: true,
  lostReason: null,
  student: null,
  studentCode: null,
  convertedAt: null,
  createdAt: '2026-11-10T10:00:00Z',
  createdBy: 'رنا',
  notes: [{ id: 'n1', text: 'حكينا، بدها تشوف الأسعار', by: 'رنا', at: '2026-11-11T10:00:00Z' }],
  offer: {
    id: 'o1',
    programId: 'p1',
    programName: 'Medicine',
    universityName: 'Altinbas University',
    currency: 'USD',
    basePrice: 10000,
    minimumPrice: 9000,
    firstPrice: 9500,
    firstOfferedAt: '2026-11-12T10:00:00Z',
    finalPrice: 8500,
    discount: 1500,
    cashback: 0,
    validUntil: null,
    exception: null,
    status: 'PendingApproval',
    needsApproval: true,
    offeredBy: 'رنا',
    offeredAt: '2026-11-14T10:00:00Z',
    decidedBy: null,
    decidedAt: null,
    decisionNote: null,
    applicationId: null,
    expired: false,
  },
  canReassign: true,
  canApproveOffer: true,
}

function body(init?: RequestInit) {
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function routes(calls: Call[], detail: LeadDetail = lead): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/leads')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/api/leads/consultants')) return json([{ id: 'u1', name: 'رنا' }])
      if (url.includes('/api/leads?') || (url.endsWith('/api/leads') && method === 'GET')) return json(page)
      return json(detail)
    },
  ]
}

describe('Sales inquiries', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists inquiries with what needs following up and what is unattributed', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/sales')
    const link = await screen.findByRole('link', { name: 'سارة الحلبي' }, slow)
    expect(link).toHaveAttribute('href', '/sales/l1')
    const row = link.closest('tr')!
    expect(row).toHaveTextContent('غير منسوب')
    expect(row).toHaveTextContent('بانتظار الموافقة')
    expect(row).toHaveTextContent('رنا')
    expect(screen.getByRole('tab', { name: 'تبعي' })).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('tab', { name: 'عروض للموافقة' })))
    await waitFor(() => expect(calls.some((c) => c.url.includes('view=offers'))).toBe(true))
  })

  it("a consultant sees only their own, without colleagues' names", async () => {
    mockApi({ signedIn: consultant, routes: routes([]) })
    await renderApp('/sales')
    const link = await screen.findByRole('link', { name: 'سارة الحلبي' }, slow)
    expect(screen.queryByRole('tab', { name: 'تبعي' })).not.toBeInTheDocument()
    expect(link.closest('tr')).not.toHaveTextContent('رنا')
  })

  it('adds an inquiry with its broadcast ID only when it came from a broadcast', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: consultant, routes: routes(calls) })
    await renderApp('/sales')
    const add = await screen.findByRole('button', { name: '+ استفسار جديد' }, slow)
    await act(async () => fireEvent.click(add))
    const dialog = screen.getByRole('dialog')
    expect(within(dialog).queryByLabelText('معرّف البث')).not.toBeInTheDocument()

    await act(async () => fireEvent.change(within(dialog).getByLabelText('الاسم'), { target: { value: 'زائر' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('الهاتف'), { target: { value: '+963 900' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('المصدر'), { target: { value: 'Broadcast' } }))
    await act(async () => fireEvent.change(within(dialog).getByLabelText('معرّف البث'), { target: { value: 'LIVE-1' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'POST' && c.url.endsWith('/api/leads'))?.body).toMatchObject({
        fullName: 'زائر',
        phone: '+963 900',
        source: 'Broadcast',
        broadcastRef: 'LIVE-1',
        referrerName: null,
      }),
    )
  })

  it('shows the first offer next to the final one and lets the manager approve', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/sales/l1')
    const offer = await screen.findByRole('region', { name: 'عرض السعر' }, slow)
    expect(offer).toHaveTextContent('العرض الأول')
    expect(offer).toHaveTextContent('$9,500')
    expect(offer).toHaveTextContent('$8,500')
    expect(offer).toHaveTextContent('العرض بانتظار موافقة مدير المبيعات.')

    await act(async () => fireEvent.click(within(offer).getByRole('button', { name: 'موافقة' })))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/api/leads/l1/offer/approve'))).toBe(true))
  })

  it("says why a cashback is refused: with the agent's share it would pass Everest's commission", async () => {
    // What is left comes only to those who see commissions; a consultant gets the rule alone.
    for (const [extra, text] of [
      [{ available: 200, currency: 'USD' }, /ما ضل من عمولة إيفرست على هالطلب غير 200 USD/],
      [{}, /الكاش باك وحصة الوكيل سوا ما بيتجاوزوا عمولة إيفرست على هالطلب/],
    ] as const) {
      mockApi({
        signedIn: admin,
        routes: [
          (url, method) => (method === 'POST' && url.endsWith('/offer/approve') ? json({ title: 'x', code: 'cashback_exceeds', ...extra }, 409) : undefined),
          ...routes([]),
        ],
      })
      const { unmount } = await renderApp('/sales/l1')
      const offer = await screen.findByRole('region', { name: 'عرض السعر' }, slow)
      await act(async () => fireEvent.click(within(offer).getByRole('button', { name: 'موافقة' })))
      expect(await within(offer).findByText(text, {}, slow)).toBeInTheDocument()
      unmount()
    }
  })

  it('an offer past its date says so and is made again before it is approved', async () => {
    const expired: LeadDetail = { ...lead, offer: { ...lead.offer!, validUntil: '2026-11-15', expired: true } }
    mockApi({ signedIn: admin, routes: routes([], expired) })
    await renderApp('/sales/l1')
    const offer = await screen.findByRole('region', { name: 'عرض السعر' }, slow)
    expect(offer).toHaveTextContent('صلاحية هالعرض خلصت بتاريخ 15 تشرين الثاني 2026. جدّده بتاريخ جديد قبل أي خطوة تانية.')
    expect(within(offer).queryByRole('button', { name: 'موافقة' })).toBeNull()
    expect(within(offer).getByRole('button', { name: 'رفض' })).toBeInTheDocument()
    expect(within(offer).getByRole('button', { name: 'تعديل العرض' })).toBeInTheDocument()
  })

  it('says in the list that an offer is past its date, and words the offer notices', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/sales')
    expect(await screen.findByText('العرض منتهي', {}, slow)).toBeInTheDocument()

    const say = (type: string, data: Record<string, string>) => messageText(i18n.getFixedT('ar'), type, data, 'ar')
    expect(say('OfferApprovalNeeded', { name: 'سارة', program: 'طب', status: 'PendingApproval' })).toBe('عرض سعر سارة (طب) بيستنى موافقتك')
    expect(say('OfferDecided', { name: 'سارة', status: 'Approved' })).toBe('انوافق على عرض سعر سارة')
    expect(say('OfferDecided', { name: 'سارة', status: 'Rejected' })).toBe('انرفض عرض سعر سارة')
    expect(say('ApplicationCancelled', { student: 'عمر', code: 'EVER-000001', reason: 'غيّر رأيه', stage: 'Cancelled' })).toBe(
      'انلغى طلب عمر (EVER-000001) قبل التسجيل: غيّر رأيه',
    )
  })

  it('a consultant has no approve button and converts by passport', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: consultant, routes: routes(calls, { ...lead, canApproveOffer: false, canReassign: false }) })
    await renderApp('/sales/l1')
    const convert = await screen.findByRole('button', { name: 'تحويل لطالب' }, slow)
    expect(screen.queryByRole('button', { name: 'موافقة' })).not.toBeInTheDocument()

    await act(async () => fireEvent.click(convert))
    const dialog = screen.getByRole('dialog')
    const passport = within(dialog).getByRole('textbox', { name: 'رقم الجواز' })
    const country = within(dialog).getByRole('textbox', { name: 'بلد الجواز (حرفين)' })
    await act(async () => fireEvent.change(passport, { target: { value: 'N12' } }))
    await act(async () => fireEvent.change(country, { target: { value: 'T' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'تحويل' })))
    expect(passport).toHaveAccessibleDescription(/رقم الجواز قصير/)
    expect(country).toHaveAccessibleDescription(/بحرفين/)
    expect(calls.some((c) => c.url.endsWith('/convert'))).toBe(false)

    await act(async () => fireEvent.change(passport, { target: { value: 'N1234567' } }))
    await act(async () => fireEvent.change(country, { target: { value: 'tr' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'تحويل' })))
    await waitFor(() =>
      expect(calls.find((c) => c.url.endsWith('/convert'))?.body).toEqual({
        passportNumber: 'N1234567',
        passportCountry: 'TR',
        nationality: null,
        birthDate: null,
      }),
    )
  })
})
