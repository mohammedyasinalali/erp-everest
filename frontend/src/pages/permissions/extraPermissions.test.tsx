import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import i18n from '../../i18n'
import { messageText } from '../../notifications/text'
import type { ExtraPermissionRow, GrantOptions } from '../../permissions/types'
import { json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }
const manager = { ...staff, position: 'SalesManager' as const }

const row: ExtraPermissionRow = {
  id: 'x1',
  user: { id: 'e1', name: 'سامر' },
  position: 'Marketing',
  permission: 'grants.view',
  grantedBy: { id: '2', name: 'ريم' },
  grantedAt: '2026-12-01T09:00:00Z',
}

const options: GrantOptions = {
  permissions: [
    { permission: 'leads.manage', needs: null },
    { permission: 'grants.view', needs: null },
    { permission: 'grants.sell', needs: 'grants.view' },
    { permission: 'students.direct', needs: null },
  ],
  people: [
    { id: 'e1', name: 'سامر', position: 'Marketing', holds: ['grants.view'] },
    { id: 'e2', name: 'لانا', position: 'Hospitality', holds: ['services.manage'] },
    { id: 'e3', name: 'هادي', position: 'Ceo', holds: ['leads.manage', 'grants.view', 'grants.sell', 'students.direct'] },
  ],
}

type Call = { url: string; body: unknown }

function routes(calls: Call[], answer: () => Response = () => json([row])): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return answer()
    },
    (url) => (url.endsWith('/api/extra-permissions/options') ? json(options) : undefined),
    (url) => (url.endsWith('/api/extra-permissions') ? json([row]) : undefined),
  ]
}

describe('Extra permissions', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('a manager gives an employee what they lack, with whatever it needs', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: manager, routes: routes(calls) })
    await renderApp('/permissions')

    const give = await screen.findByRole('button', { name: '+ إعطاء صلاحيات' }, slow)
    expect(screen.getByRole('link', { name: 'الصلاحيات الإضافية' })).toBeInTheDocument()
    await act(async () => fireEvent.click(give))
    const dialog = screen.getByRole('dialog', { name: 'إعطاء صلاحيات إضافية' })
    await within(dialog).findByRole('option', { name: 'لانا · ضيافة' })
    const person = within(dialog).getByRole('combobox', { name: 'الموظف' })
    expect(within(dialog).queryByRole('checkbox')).not.toBeInTheDocument()

    // Only what they don't have already; someone with everything is told so.
    fireEvent.change(person, { target: { value: 'e1' } })
    expect(within(dialog).queryByRole('checkbox', { name: 'عرض المنح' })).not.toBeInTheDocument()
    expect(within(dialog).getByRole('checkbox', { name: 'بيع المنح' })).toBeInTheDocument()
    fireEvent.change(person, { target: { value: 'e3' } })
    expect(within(dialog).getByText('هادي عنده كل الصلاحيات يلي بتقدر تعطيها.')).toBeInTheDocument()

    fireEvent.change(person, { target: { value: 'e2' } })
    const submit = within(dialog).getByRole('button', { name: 'أعطِ الصلاحيات' })
    await act(async () => fireEvent.click(submit))
    expect(within(dialog).getByRole('alert')).toBeInTheDocument()
    expect(calls).toHaveLength(0)

    const sales = within(dialog).getByRole('group', { name: 'المبيعات والمنح' })
    const view = within(sales).getByRole('checkbox', { name: 'عرض المنح' })
    const sell = within(sales).getByRole('checkbox', { name: 'بيع المنح' })
    fireEvent.click(sell)
    expect(view).toBeChecked()
    fireEvent.click(view)
    expect(sell).not.toBeChecked()
    fireEvent.click(sell)
    await act(async () => fireEvent.click(submit))
    await waitFor(() => expect(calls).toEqual([{ url: '/api/extra-permissions', body: { userId: 'e2', permissions: ['grants.sell', 'grants.view'] } }]))
  })

  it('takes one back after asking', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: manager, routes: routes(calls, () => new Response(null, { status: 204 })) })
    await renderApp('/permissions')

    const line = await screen.findByRole('row', { name: /سامر/ }, slow)
    expect(line).toHaveTextContent('ريم')
    await act(async () => fireEvent.click(within(line).getByRole('button', { name: 'إلغاء عرض المنح لـ سامر' })))
    const dialog = screen.getByRole('dialog', { name: 'إلغاء صلاحية' })
    expect(calls).toHaveLength(0)
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إلغاء الصلاحية' })))
    await waitFor(() => expect(calls.map((c) => c.url)).toEqual(['/api/extra-permissions/x1/revoke']))
  })

  it('shows an employee what they were given while the app is open', async () => {
    let given = false
    const note = { id: 'n1', type: 'PermissionsGranted', data: { by: 'ريم', permissions: 'audit.view' }, link: null, createdAt: '2026-12-01T09:00:00Z', isRead: false }
    const me = { ...staff }
    mockApi({
      signedIn: me,
      routes: [
        (url) => (url.endsWith('/api/auth/me') ? json({ ...me, permissions: given ? ['audit.view'] : [] }) : undefined),
        (url) => (url.endsWith('/api/notifications') ? json({ unread: given ? 1 : 0, items: given ? [note] : [] }) : undefined),
      ],
    })
    const { queryClient } = await renderApp('/')
    await screen.findByRole('link', { name: 'الطلاب' }, slow)
    await waitFor(() => expect(queryClient.getQueryData(['notifications'])).toBeDefined())
    expect(screen.queryByRole('link', { name: 'سجل النشاط' })).not.toBeInTheDocument()
    given = true
    await act(async () => queryClient.invalidateQueries({ queryKey: ['notifications'] }))
    expect(await screen.findByRole('link', { name: 'سجل النشاط' }, slow)).toBeInTheDocument()
  })

  it('names the permissions in the notification', () => {
    const data = { by: 'ريم', permissions: 'grants.sell grants.view' }
    expect(messageText(i18n.getFixedT('ar'), 'PermissionsGranted', data, 'ar')).toBe('ريم أعطاك صلاحيات إضافية: بيع المنح وعرض المنح')
    expect(messageText(i18n.getFixedT('en'), 'PermissionsRevoked', data, 'en')).toMatch(/^ريم took back permissions you had: .+ and .+$/)
  })
})
