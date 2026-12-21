import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { DelegationOptions, DelegationRow } from '../../delegations/types'
import { companyDay } from '../../lib/format'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const row: DelegationRow = {
  id: 'd1',
  code: 'DLG-000007',
  delegator: { id: 'm1', name: 'ريم' },
  delegate: { id: 'e1', name: 'سامر' },
  permissions: ['grants.view', 'leads.all'],
  reason: 'إجازة أسبوع',
  startsAt: '2026-12-01T09:00:00Z',
  endsAt: '2026-12-08T20:59:59Z',
  status: 'Pending',
  inForce: false,
  expired: false,
  requestedAt: '2026-12-01T09:00:00Z',
  decidedBy: null,
  decidedAt: null,
  decisionNote: null,
  revokedBy: null,
  revokedAt: null,
  canDecide: false,
  canRevoke: false,
}

type Call = { url: string; method: string; body: unknown }

function routes(calls: Call[], rows: DelegationRow[], options: DelegationOptions): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: JSON.parse(String(init!.body)) })
      return json(row, method === 'POST' && url.endsWith('/delegations') ? 201 : 200)
    },
    (url) => (url.endsWith('/api/delegations/options') ? json(options) : undefined),
    (url) => (url.endsWith('/api/delegations') ? json(rows) : undefined),
    (url) => (url.endsWith('/api/tasks/assignees') ? json([{ id: 'e1', name: 'سامر' }]) : undefined),
  ]
}

describe('Delegations (R11-03)', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('a manager asks to lend part of their own permissions until a day, with a reason', async () => {
    const calls: Call[] = []
    const options: DelegationOptions = { canRequest: true, canApprove: false, delegable: ['grants.view', 'leads.all'], maxDays: 90 }
    mockApi({ signedIn: { ...staff, position: 'SalesManager' }, routes: routes(calls, [], options) })
    await renderApp('/delegations')

    expect(await screen.findByText('ما في تفويضات.', {}, slow)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'التفويضات' })).toBeInTheDocument()
    await act(async () => fireEvent.click(await screen.findByRole('button', { name: '+ تفويض جديد' })))
    const dialog = screen.getByRole('dialog', { name: 'تفويض جديد' })
    await within(dialog).findByRole('option', { name: 'سامر' })
    const employee = within(dialog).getByRole('combobox', { name: 'الموظف' })
    const permission = within(dialog).getByRole('checkbox', { name: 'عرض المنح' })
    const until = within(dialog).getByLabelText('بينتهي آخر يوم')
    const reason = within(dialog).getByRole('textbox', { name: 'السبب' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أرسل للموافقة' })))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('صلّح هالحقول: الموظف، النطاق، بينتهي آخر يوم، السبب.')
    expect(permission).toHaveAccessibleDescription(/اختار صلاحية/)
    expect(calls).toHaveLength(0)

    const inDays = (days: number) => companyDay(new Date(Date.now() + days * 24 * 60 * 60 * 1000).toISOString())
    fireEvent.change(employee, { target: { value: 'e1' } })
    fireEvent.click(permission)
    fireEvent.change(until, { target: { value: inDays(120) } })
    fireEvent.change(reason, { target: { value: 'إجازة' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أرسل للموافقة' })))
    expect(until).toHaveAccessibleDescription(/أو قبله/)
    expect(calls).toHaveLength(0)

    fireEvent.change(until, { target: { value: inDays(10) } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'أرسل للموافقة' })))

    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]).toMatchObject({
      url: '/api/delegations',
      method: 'POST',
      body: { delegateId: 'e1', permissions: ['grants.view'], reason: 'إجازة' },
    })
    expect(new Date((calls[0].body as { endsAt: string }).endsAt).getTime()).toBe(new Date(`${inDays(10)}T20:59:59Z`).getTime())
  })

  it('the deputy refuses only with a reason, and approves with one click', async () => {
    const calls: Call[] = []
    const options: DelegationOptions = { canRequest: true, canApprove: true, delegable: [], maxDays: 90 }
    mockApi({
      signedIn: { ...admin, permissions: [...(admin.permissions ?? []), 'delegations.approve'] },
      routes: routes(calls, [{ ...row, canDecide: true, canRevoke: true }], options),
    })
    await renderApp('/delegations')

    const line = await screen.findByRole('row', { name: /DLG-000007/ }, slow)
    expect(within(line).getByText('عرض المنح')).toBeInTheDocument()
    expect(within(line).getByText('بانتظار الموافقة')).toBeInTheDocument()

    await act(async () => fireEvent.click(within(line).getByRole('button', { name: 'رفض' })))
    let dialog = screen.getByRole('dialog', { name: 'رفض DLG-000007' })
    const why = within(dialog).getByRole('textbox', { name: 'سبب الرفض' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفض' })))
    expect(why).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(why, { target: { value: 'مو ضروري' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'رفض' })))

    await act(async () => fireEvent.click(within(line).getByRole('button', { name: 'موافقة' })))
    dialog = screen.getByRole('dialog', { name: 'الموافقة على DLG-000007' })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'موافقة' })))

    await waitFor(() =>
      expect(calls).toEqual([
        { url: '/api/delegations/d1/reject', method: 'POST', body: { note: 'مو ضروري' } },
        { url: '/api/delegations/d1/approve', method: 'POST', body: { note: null } },
      ]),
    )
  })

  it('an employee sees what is lent to them and its state, with nothing to decide', async () => {
    const options: DelegationOptions = { canRequest: false, canApprove: false, delegable: [], maxDays: 90 }
    mockApi({
      signedIn: { ...staff, permissions: ['grants.view'], delegatedPermissions: ['grants.view'] },
      routes: routes([], [{ ...row, status: 'Approved', inForce: true }], options),
    })
    await renderApp('/delegations')

    const line = await screen.findByRole('row', { name: /DLG-000007/ }, slow)
    expect(within(line).getByText('ساري')).toBeInTheDocument()
    expect(within(line).queryByRole('button')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ تفويض جديد' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'التفويضات' })).toBeInTheDocument()
  })
})
