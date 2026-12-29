import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { ApplicationDetail } from '../../applications/types'
import type { DisputeView } from '../../disputes/types'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const detail: ApplicationDetail = {
  application: {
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
    stage: 'FinalAcceptance',
    stageChangedAt: '2026-12-10T09:00:00Z',
    stageNote: null,
    visaStatus: 'NotStarted',
    offerExpiresOn: null,
    agent: { id: 'a1', name: 'أحمد العلي' },
    createdAt: '2026-12-10T09:00:00Z',
  },
  history: [],
  files: [],
  enrollmentId: 'e1',
  visaNote: null,
  cancelReason: null,
  nextStages: [],
  canEdit: false,
  canCancel: false,
  canProcess: false,
}

const dispute: DisputeView = {
  id: 'd1',
  applicationId: 'p1',
  applicationCode: 'EVER-000001',
  student: { id: 's1', name: 'عمر الشامي' },
  university: 'Bahçeşehir University',
  protectionDays: 30,
  status: 'Open',
  authority: 'Management',
  note: 'الجواز وصل من وكيلين',
  openedBy: { id: '2', name: 'سارة' },
  openedAt: '2026-12-15T09:00:00Z',
  claims: [
    { id: 'c1', kind: 'Agent', claimant: { id: 'a2', name: 'خالد' }, submittedOn: '2026-10-01', evidence: 'إيميل', isIncumbent: false },
    { id: 'c0', kind: 'Agent', claimant: { id: 'a1', name: 'أحمد العلي' }, submittedOn: '2026-10-20', evidence: null, isIncumbent: true },
  ],
  suggestedClaimId: 'c1',
  winnerClaimId: null,
  decision: null,
  resolvedBy: null,
  resolvedAt: null,
  canResolve: true,
}

type Call = { url: string; method: string; body: unknown }

function routes(calls: Call[], disputes: DisputeView[]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: JSON.parse(String(init!.body)) })
      return url.includes('/resolve') ? json({ ...dispute, status: 'Resolved', winnerClaimId: 'c1' }) : json(dispute, 201)
    },
    (url) => (url.endsWith('/api/applications/p1/disputes') ? json(disputes) : undefined),
    (url) => (url.endsWith('/api/applications/p1') ? json(detail) : undefined),
    (url) => (url.endsWith('/api/disputes') ? json(disputes) : undefined),
    (url) =>
      url.includes('/api/agents?')
        ? json([
            { id: 'a1', fullName: 'أحمد العلي' },
            { id: 'a2', fullName: 'خالد' },
          ])
        : undefined,
  ]
}

describe('Source disputes (R03-03)', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('admissions puts a second agent on record against the application', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: { ...staff, permissions: ['admissions.process'] }, routes: routes(calls, []) })
    await renderApp('/applications/p1')

    const card = (await screen.findByRole('heading', { name: 'نزاعات المصدر' }, slow)).closest('section')!
    expect(await within(card).findByText('ما في نزاع على مصدر هالطلب.')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(card).getByRole('button', { name: 'نزاع على المصدر' })))
    const dialog = screen.getByRole('dialog', { name: 'نزاع على مصدر الطلب' })
    await within(dialog).findByRole('option', { name: 'خالد' })
    // Both missing fields are marked at once.
    const papers = within(dialog).getByLabelText('تاريخ أول أوراق')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل الادعاء' })))
    expect(within(dialog).getByRole('combobox', { name: 'المصدر' })).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(papers).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(within(dialog).getByRole('combobox', { name: 'المصدر' }), { target: { value: 'a2' } })
    fireEvent.change(papers, { target: { value: '2026-10-01' } })
    fireEvent.change(within(dialog).getByLabelText('الدليل'), { target: { value: 'إيميل' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'سجّل الادعاء' })))

    await waitFor(() =>
      expect(calls).toEqual([
        {
          url: '/api/applications/p1/disputes',
          method: 'POST',
          body: { claimantKind: 'Agent', claimantId: 'a2', submittedOn: '2026-10-01', evidence: 'إيميل', incumbentSubmittedOn: null, note: null },
        },
      ]),
    )
  })

  it('a staff member without the right sees the dispute but can neither open nor settle one', async () => {
    mockApi({ signedIn: staff, routes: routes([], [{ ...dispute, canResolve: false }]) })
    await renderApp('/applications/p1')
    const card = (await screen.findByRole('heading', { name: 'نزاعات المصدر' }, slow)).closest('section')!
    expect(await within(card).findByText('عمولة الوكيل على هالتسجيل موقوفة لحتى ينحسم النزاع.')).toBeInTheDocument()
    expect(within(card).getByText('بيحسمه النائب أو المدير التنفيذي')).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'نزاع على المصدر' })).not.toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'احسم النزاع' })).not.toBeInTheDocument()
  })

  it('the CEO settles it from the list, the rule’s pick chosen first, with a reason', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, [dispute]) })
    await renderApp('/disputes')

    const section = await screen.findByRole('region', { name: 'EVER-000001' }, slow)
    expect(within(section).getByText('الجامعة بتحمي أول مصدر 30 يوم.')).toBeInTheDocument()
    const first = within(section).getByRole('row', { name: /خالد/ })
    expect(within(first).getByText('حسب القاعدة')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'نزاعات المصدر' })).toBeInTheDocument()

    await act(async () => fireEvent.click(within(section).getByRole('button', { name: 'احسم النزاع' })))
    const dialog = screen.getByRole('dialog', { name: 'حسم نزاع المصدر' })
    expect(within(dialog).getByRole('radio', { name: /خالد/ })).toBeChecked()
    fireEvent.change(within(dialog).getByLabelText('سبب القرار'), { target: { value: 'أوراقه أبكر' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'احسم النزاع' })))
    await waitFor(() =>
      expect(calls).toEqual([{ url: '/api/disputes/d1/resolve', method: 'POST', body: { winnerClaimId: 'c1', decision: 'أوراقه أبكر' } }]),
    )
  })
})
