import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CurrentUser } from '../../auth/types'
import type { AlertPolicy, AlertRow, DailyReportRow, DetailsPage, ManagementSummary } from '../../reports/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

type Call = { url: string; method: string; body: unknown }

const summary: ManagementSummary = {
  generatedAt: '2026-11-16T09:00:00Z',
  today: '2026-11-16',
  period: 'season',
  from: '2026-09-01',
  to: '2026-11-16',
  season: { id: 's1', name: '2026-2027', startsOn: '2026-09-01', endsOn: '2027-08-31', target: 4000, day: 77, length: 365, daysLeft: 288 },
  seasons: [
    { id: 's1', name: '2026-2027', startsOn: '2026-09-01', endsOn: '2027-08-31', target: 4000 },
    { id: 's0', name: '2025-2026', startsOn: '2025-09-01', endsOn: '2026-08-31', target: 3000 },
  ],
  dataSince: '2026-09-01',
  liquidity: {
    available: true,
    unavailable: null,
    lines: [{ currency: 'USD', available: 40000, inTransit: 0, heldForOthers: 0, monthlySpending: 25000, months: 1.6, warning: true }],
  },
  netAssets: [{ currency: 'USD', cash: 40000, owedToUs: 0, commissions: 9000, grants: 0, assets: 2500, owedByUs: 2500, total: 49000 }],
  commitments: [{ status: 'Due', amount: { amount: 2500, currency: 'USD' }, count: 3 }],
  approvals: [
    { kind: 'PayoutsRequested', count: 2, link: '/management/payouts' },
    { kind: 'OffersPending', count: 0, link: '/sales?view=offers' },
  ],
  receivables: { confirmed: [{ amount: 9000, currency: 'USD' }], expected: [] },
  aging: [
    { group: 'OwedToUs', currency: 'USD', notDue: 300, late30: 400, late60: 0, late90: 0, older: 60, noDate: 0, total: 760 },
    { group: 'OwedByUs', currency: 'USD', notDue: 0, late30: 0, late60: 0, late90: 0, older: 900, noDate: 0, total: 900 },
  ],
  collections: [{ currency: 'USD', cash: 800, restrictedBalance: 0, scholarships: 300, total: 1100 }],
  profit: [{ currency: 'USD', partner: 5000, confirmed: 3000, agentShares: 1500, cashback: 200, services: 0, profit: 3300 }],
  counts: { applications: 40, applicants: 35, registrations: 24, registeredPeople: 22 },
  target: {
    target: 4000,
    daysLeft: 80,
    ended: false,
    people: { achieved: 2400, remaining: 1600, requiredDaily: 20, shortfall: 0, reached: false },
    registrations: { achieved: 2399, remaining: 1601, requiredDaily: 21, shortfall: 0, reached: false },
  },
  comparisons: [
    {
      span: 'Day',
      from: '2026-11-16',
      to: '2026-11-16',
      previousFrom: '2026-11-15',
      previousTo: '2026-11-15',
      unavailable: null,
      metrics: [
        { metric: 'applications', current: 6, previous: 5, difference: 1, percent: 20 },
        { metric: 'applicants', current: 3, previous: 0, difference: 3, percent: null },
        { metric: 'registrations', current: 1, previous: 1, difference: 0, percent: 0 },
        { metric: 'people', current: 1, previous: 1, difference: 0, percent: 0 },
      ],
    },
    {
      span: 'Year',
      from: '2026-01-01',
      to: '2026-11-16',
      previousFrom: '2025-01-01',
      previousTo: '2025-11-16',
      unavailable: 'noData',
      metrics: [
        { metric: 'applications', current: 40, previous: null, difference: null, percent: null },
        { metric: 'applicants', current: 35, previous: null, difference: null, percent: null },
        { metric: 'registrations', current: 24, previous: null, difference: null, percent: null },
        { metric: 'people', current: 22, previous: null, difference: null, percent: null },
      ],
    },
  ],
}

const details: DetailsPage = {
  metric: 'collections',
  from: '2026-09-01',
  to: '2026-11-16',
  count: 2,
  sums: [{ amount: 1100, currency: 'USD' }],
  rows: [
    { title: 'عمر الشامي', subtitle: 'EVER-000001', date: '2026-11-16', amount: { amount: 800, currency: 'USD' }, link: '/commissions/c1' },
    { title: 'عمر الشامي', subtitle: 'EVER-000001', date: '2026-11-16', amount: { amount: 300, currency: 'USD' }, link: '/commissions/c1' },
  ],
}

const reports: DailyReportRow[] = [
  { id: 'r2', date: '2026-11-16', trigger: 'Scheduled', generatedAt: '2026-11-16T04:00:00Z', deliveredAt: null, deliveryAttempts: 2, deliveryError: 'Nobody active can receive the report.' },
  { id: 'r1', date: '2026-11-15', trigger: 'Manual', generatedAt: '2026-11-15T04:00:00Z', deliveredAt: '2026-11-15T04:00:01Z', deliveryAttempts: 1, deliveryError: null },
]

const alerts: AlertRow[] = [
  { id: 'a1', kind: 'LargeCollection', data: { amount: '1200', currency: 'USD', collectionKind: 'Cash', student: 'عمر الشامي' }, link: '/commissions/c1', at: '2026-11-16T08:00:00Z', by: 'سارة', policyVersion: 1 },
]

const policy: AlertPolicy = { version: 1, largeAmounts: { USD: 1000 }, setBy: 'محمد', setAt: '2026-11-15T08:00:00Z' }

function body(init?: RequestInit) {
  return init?.body ? JSON.parse(String(init.body)) : undefined
}

function routes(calls: Call[]): Route[] {
  return [
    (url, method, init) => {
      if (!url.includes('/api/reports')) return undefined
      calls.push({ url, method, body: body(init) })
      if (url.includes('/api/reports/management/')) return json(details)
      if (url.includes('/api/reports/management')) return json(summary)
      if (url.includes('/deliver')) return json({ ...reports[0], deliveredAt: '2026-11-16T09:00:00Z', deliveryAttempts: 3, deliveryError: null })
      if (url.endsWith('/api/reports/daily') && method === 'POST') return json(reports[0])
      if (url.endsWith('/api/reports/daily')) return json(reports)
      if (url.includes('/api/reports/alerts')) return json(alerts)
      if (url.includes('/api/reports/alert-policy') && method === 'PUT') return json({ ...policy, version: 2, largeAmounts: (body(init) as { largeAmounts: AlertPolicy['largeAmounts'] }).largeAmounts })
      if (url.includes('/api/reports/alert-policy')) return json(policy)
      return undefined
    },
  ]
}

describe('Management dashboard and reports', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('starts with liquidity, commitments and approvals, and every figure opens its rows', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/management')
    const now = await screen.findByRole('region', { name: 'السيولة والالتزامات والموافقات' }, slow)
    // R08-03: 40000 against 25000 a month is 1.6 months, under two: a warning.
    expect(within(now).getByRole('link', { name: '$40,000' })).toHaveAttribute('href', '/management/liquidity?period=season&season=s1')
    expect(now).toHaveTextContent('USD: 1.6 شهر بس، أقل من شهرين')
    expect(now).toHaveTextContent('$2,500')
    expect(within(now).getByRole('link', { name: '2 دفعات للوكلاء بتستنى موافقتك' })).toHaveAttribute('href', '/management/payouts')
    // R08-03: what we own less what we owe, with its parts.
    expect(within(now).getByRole('link', { name: '$49,000' })).toHaveAttribute('href', expect.stringMatching(/^\/management\/netAssets/))
    expect(now).toHaveTextContent('نقد $40,000 · عمولات مؤكدة على الجهات $9,000 · أصول $2,500 · علينا $2,500')
    // Nothing waiting isn't listed.
    expect(now).not.toHaveTextContent('عروض أسعار')

    expect(screen.getByRole('link', { name: '$1,100' })).toHaveAttribute('href', '/management/collections?period=season&season=s1')
    expect(screen.getAllByRole('link', { name: '22' })[0]).toHaveAttribute('href', '/management/people?period=season&season=s1')

    const target = screen.getByRole('region', { name: 'هدف 4000 · 2026-2027' })
    expect(target).toHaveTextContent('المطلوب 20 باليوم · ضايل 1600')
    expect(target).toHaveTextContent('المطلوب 21 باليوم · ضايل 1601')
    expect(within(target).getByRole('link', { name: '2400' })).toHaveAttribute('href', '/management/people?period=season&season=s1')

    const compare = screen.getByRole('region', { name: 'المقارنة بنفس الفترة المنقضية' })
    expect(compare).toHaveTextContent('كانت 5 · +20%')
    // The figure now and the one before it each open their own days.
    const day = '/management/applications?period=custom&season=s1'
    expect(within(compare).getByRole('link', { name: '6' })).toHaveAttribute('href', `${day}&from=2026-11-16&to=2026-11-16`)
    expect(within(compare).getByRole('link', { name: '5' })).toHaveAttribute('href', `${day}&from=2026-11-15&to=2026-11-15`)
    // No rate against zero: the difference only.
    expect(compare).toHaveTextContent('كانت 0 · فرق +3')
    expect(compare).toHaveTextContent('غير متاح: ما في بيانات مسجلة بهديك الفترة')

    await act(async () => fireEvent.change(screen.getByLabelText('الموسم'), { target: { value: 's0' } }))
    await waitFor(() => expect(calls.some((c) => c.url.includes('season=s0'))).toBe(true))
  })

  it('shows what is still open by how late it is, with a way to its rows', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/management')
    const aging = await screen.findByRole('region', { name: 'آجال الديون والتحصيل' }, slow)
    // R08-03: one row per group and currency, each amount under how late it is.
    const owed = within(aging).getByRole('row', { name: /ديون وسلف إلنا/ })
    expect(within(owed).getAllByRole('cell').map((c) => c.textContent)).toEqual(['$300', '$400', '—', '—', '$60', '—', '$760'])
    expect(within(aging).getAllByRole('columnheader').map((c) => c.textContent)).toEqual([
      'البند', 'لسا ما استحق', 'متأخر 1-30 يوم', '31-60 يوم', '61-90 يوم', 'فوق 90 يوم', 'بلا تاريخ', 'المجموع',
    ])
    expect(within(aging).getByRole('row', { name: /ديون علينا/ })).toHaveTextContent('$900')
    expect(within(aging).getByRole('link', { name: 'كل البنود' })).toHaveAttribute('href', '/management/aging?period=season&season=s1')
  })

  it('narrows the figures to a market and a currency, and carries both into the details', async () => {
    const calls: Call[] = []
    const markets: Route = (url) =>
      url.endsWith('/api/markets') ? json([{ id: 'm1', nameAr: 'العربي', nameEn: 'Arab', nameTr: 'Arap', isActive: true, isFounder: false, canAddAgents: true }]) : undefined
    mockApi({ signedIn: admin, routes: [markets, ...routes(calls)] })
    await renderApp('/management?period=month')
    await screen.findByRole('option', { name: 'العربي' }, slow)
    await act(async () => fireEvent.change(screen.getByLabelText('السوق'), { target: { value: 'm1' } }))
    await act(async () => fireEvent.change(screen.getByLabelText('العملة'), { target: { value: 'USD' } }))
    await waitFor(() => expect(calls.some((c) => c.url.includes('period=month&market=m1&currency=USD'))).toBe(true))
    expect(screen.getByText(/السيولة وصافي الأصول والموافقات للشركة كلها/)).toBeInTheDocument()
    const link = await screen.findByRole('link', { name: '$1,100' })
    expect(link.getAttribute('href')).toMatch(/market=m1&currency=USD$/)
    await act(async () => fireEvent.click(link))
    expect(await screen.findByText(/· العربي · USD/, {}, slow)).toBeInTheDocument()
  })

  it('lists the rows behind a figure with their total', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/management/collections?period=season&season=s1')
    expect(await screen.findByRole('heading', { name: 'التحصيل' }, slow)).toBeInTheDocument()
    expect(screen.getByText(/سطرين|2 سطر/)).toBeInTheDocument()
    expect(screen.getByText(/المجموع: \$1,100/)).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: 'عمر الشامي' })[0]).toHaveAttribute('href', '/commissions/c1')
  })

  it('opens on this month while the season has not started, and says so', async () => {
    const ahead = { id: 's2', name: '2027-2028', startsOn: '2027-09-01', endsOn: '2028-08-31', target: 4000 }
    const waiting: ManagementSummary = {
      ...summary,
      period: 'month',
      from: '2026-11-01',
      season: { ...ahead, day: 0, length: 366, daysLeft: 366 },
      seasons: [ahead],
    }
    const asked: string[] = []
    const only: Route = (url) => {
      if (!url.includes('/api/reports/management') || url.includes('/management/')) return undefined
      asked.push(url.slice(url.indexOf('management') + 'management'.length))
      return json(waiting)
    }
    mockApi({ signedIn: admin, routes: [only, ...routes([])] })
    await renderApp('/management')
    // Nothing was asked for, and the answer is this month: the page says why it isn't the season.
    const line = await screen.findByText(/الموسم 2027-2028 لسا ما بلّش/, {}, slow)
    expect(line).toHaveTextContent('الموسم 2027-2028 لسا ما بلّش: بيبلّش 1 أيلول 2027. لوقتها اللوحة بتفتح على هالشهر.')
    expect(asked).toEqual(['?'])
    expect(screen.getByLabelText('الفترة')).toHaveValue('month')
    // The figures' rows are asked for the month that is shown.
    expect(screen.getByRole('link', { name: '$1,100' })).toHaveAttribute('href', '/management/collections?period=month&season=s2')

    // A period the reader picks is theirs: the line keeps the season's day and drops the month.
    await act(async () => fireEvent.change(screen.getByLabelText('الفترة'), { target: { value: 'year' } }))
    await waitFor(() => expect(asked.at(-1)).toBe('?period=year'))
    expect(screen.getByText(/الموسم 2027-2028 لسا ما بلّش/)).not.toHaveTextContent('هالشهر')
  })

  it('marks what partners owe as confirmed or expected and totals the two apart', async () => {
    const owed: DetailsPage = {
      metric: 'receivables',
      from: '2026-11-01',
      to: '2026-11-16',
      count: 3,
      sums: [{ amount: 9000, currency: 'USD' }],
      parts: [
        { part: 'Confirmed', count: 2, sums: [{ amount: 9000, currency: 'USD' }] },
        { part: 'Expected', count: 1, sums: [{ amount: 1500, currency: 'USD' }] },
      ],
      rows: [
        { title: 'عمر الشامي', subtitle: 'EVER-000001', date: null, amount: { amount: 6000, currency: 'USD' }, link: '/commissions/c1', part: 'Confirmed' },
        { title: 'ليلى حداد', subtitle: 'EVER-000002', date: null, amount: { amount: 3000, currency: 'USD' }, link: '/commissions/c2', part: 'Confirmed' },
        { title: 'سامر نجار', subtitle: 'EVER-000003', date: null, amount: { amount: 1500, currency: 'USD' }, link: '/commissions/c3', part: 'Expected' },
      ],
    }
    const list: Route = (url) => (url.includes('/api/reports/management/receivables') ? json(owed) : undefined)
    mockApi({ signedIn: admin, routes: [list, ...routes([])] })
    await renderApp('/management/receivables?period=month')
    expect(await screen.findByRole('heading', { name: 'ذمم الجهات' }, slow)).toBeInTheDocument()
    // The card's figure is the confirmed total; the expected one stands beside it, never added to it.
    expect(screen.getByText('مؤكدة:', { exact: false })).toHaveTextContent('مؤكدة: $9,000 (2 سطر)')
    expect(screen.getByText('متوقعة:', { exact: false })).toHaveTextContent('متوقعة: $1,500 (سطر واحد)')
    expect(screen.queryByText(/المجموع/)).toBeNull()
    expect(screen.queryByText(/10,500/)).toBeNull()
    expect(screen.getByText(/الكرت بيحسب المؤكدة بس/)).toBeInTheDocument()
    // Each row says which of the two it is.
    expect(screen.getByRole('link', { name: 'عمر الشامي' }).closest('tr')).toHaveTextContent('مؤكدة · EVER-000001')
    expect(screen.getByRole('link', { name: 'سامر نجار' }).closest('tr')).toHaveTextContent('متوقعة · EVER-000003')
  })

  it('says under each field of a season what is wrong with it', async () => {
    const calls: Call[] = []
    const refuse: Route = (url, method, init) => {
      if (!url.endsWith('/api/reports/seasons')) return undefined
      calls.push({ url, method, body: body(init) })
      return json({ errors: { startsOn: ["Seasons can't overlap."] } }, 400)
    }
    mockApi({ signedIn: admin, routes: [refuse, ...routes([])] })
    await renderApp('/management')
    const open = await screen.findByRole('button', { name: 'المواسم' }, slow)
    await act(async () => fireEvent.click(open))
    const dialog = screen.getByRole('dialog', { name: 'المواسم' })
    const name = within(dialog).getByRole('textbox', { name: 'الاسم' })
    const target = within(dialog).getByRole('textbox', { name: 'الهدف' })
    const first = within(dialog).getByLabelText('أول يوم')
    const last = within(dialog).getByLabelText('آخر يوم')
    await act(async () => fireEvent.change(target, { target: { value: '4,000' } }))
    await act(async () => fireEvent.change(first, { target: { value: '2027-09-01' } }))
    await act(async () => fireEvent.change(last, { target: { value: '2027-08-01' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ضيف موسم' })))
    expect(name).toHaveAccessibleDescription('هالحقل لازم.')
    expect(last).toHaveAccessibleDescription(/بعد أول يوم/)
    expect(target).toHaveAccessibleDescription(/عدد صحيح/)
    expect(calls).toHaveLength(0)

    await act(async () => fireEvent.change(name, { target: { value: '2027-2028' } }))
    await act(async () => fireEvent.change(last, { target: { value: '2028-08-31' } }))
    await act(async () => fireEvent.change(target, { target: { value: '4000' } }))
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'ضيف موسم' })))
    await waitFor(() => expect(first).toHaveAccessibleDescription(/بتتداخل/))
    expect(calls).toHaveLength(1)
  })

  it('keeps a failed delivery visible and retries it', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/reports')
    const retry = await screen.findByRole('button', { name: 'أعد المحاولة' }, slow)
    expect(screen.getByText('Nobody active can receive the report.')).toBeInTheDocument()
    expect(screen.getByText('وصل')).toBeInTheDocument()
    await act(async () => fireEvent.click(retry))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/api/reports/daily/2026-11-16/deliver'))).toBe(true))
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'اعمل تقرير اليوم' })))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/api/reports/daily'))).toBe(true))
  })

  it('shows alerts in words and saves the thresholds as a new version', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/reports/alerts')
    expect(await screen.findByRole('link', { name: 'تحصيل كبير: $1,200 (نقدي) · عمر الشامي' }, slow)).toHaveAttribute('href', '/commissions/c1')
    const eur = screen.getByRole('textbox', { name: 'مبلغ كبير بالـ EUR' })
    await act(async () => fireEvent.change(eur, { target: { value: '9,00' } }))
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حفظ الحدود' })))
    expect(eur).toHaveAccessibleDescription(/أكبر من صفر/)
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
    await act(async () => fireEvent.change(eur, { target: { value: '900' } }))
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حفظ الحدود' })))
    await waitFor(() =>
      expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ largeAmounts: { USD: 1000, EUR: 900 } }),
    )
  })

  it('lists what waits for others without a link to a page the viewer cannot open', async () => {
    const deputy: CurrentUser = { ...admin, position: 'Deputy', permissions: ['reports.view', 'commissions.manage'] }
    const waiting = { ...summary, approvals: [
      { kind: 'PayrollApprovals', count: 3, link: '/payroll/approvals' },
      { kind: 'CommissionsToReview', count: 2, link: '/commissions?status=Met' },
    ] }
    mockApi({ signedIn: deputy, routes: [(url) => (url.includes('/api/reports/management') && !url.includes('/management/') ? json(waiting) : undefined), ...routes([])] })
    await renderApp('/management')
    const now = await screen.findByRole('region', { name: 'السيولة والالتزامات والموافقات' }, slow)
    expect(now).toHaveTextContent('3 بنود رواتب بتستنى موافقة')
    expect(within(now).queryByRole('link', { name: '3 بنود رواتب بتستنى موافقة' })).not.toBeInTheDocument()
    expect(within(now).getByRole('link', { name: /^2 / })).toHaveAttribute('href', '/commissions?status=Met')
  })

  it('is only for the management', async () => {
    const consultant: CurrentUser = { ...staff, position: 'SalesConsultant', permissions: ['leads.manage'] }
    mockApi({ signedIn: consultant, routes: routes([]) })
    await renderApp('/sales')
    await screen.findByRole('link', { name: 'المبيعات' }, slow)
    expect(screen.queryByRole('link', { name: 'لوحة الإدارة' })).not.toBeInTheDocument()
  })
})
