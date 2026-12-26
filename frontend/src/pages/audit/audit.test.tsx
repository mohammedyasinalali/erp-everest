import { act, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const line = (id: string, action: string, entityType: string | null, entityId: string | null, details: object | null = null) => ({
  id, at: '2026-12-10T08:00:00Z', userId: 'u', userName: 'سارة', userPosition: 'Deputy', action, entityType, entityId, details, ipAddress: null,
})

const log: Route = (url) =>
  url.includes('/api/audit?')
    ? json({
        items: [
          line('1', 'print', 'Payslip', 'p1', { page: '/payroll/payslips/p1' }),
          line('2', 'view', 'ManagementReport', 'profit'),
          line('3', 'delete', 'UniversityProgram', 'x', { Name: 'طب' }),
        ],
        hasMore: false,
      })
    : undefined

describe('Activity log', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('names prints, views and deletes, and opens only what the reader may', async () => {
    mockApi({ signedIn: { ...admin, permissions: admin.permissions!.filter((p) => p !== 'payroll.manage') }, routes: [log] })
    await renderApp('/audit')
    const row = async (text: string) => (await screen.findByText(text, { selector: 'td' }, slow)).closest('tr')!
    expect(within(await row('طباعة')).queryByRole('link')).toBeNull()
    expect(await row('طباعة')).toHaveTextContent('كشف راتب')
    expect(within(await row('فتح')).getByRole('link', { name: 'افتح' })).toHaveAttribute('href', '/management/profit')
    expect(within(await row('حذف')).queryByRole('link')).toBeNull()
  })

  it('tells the log which page was printed, without what was searched on it', async () => {
    const printed: unknown[] = []
    const print: Route = (url, method, init) => {
      if (!url.endsWith('/api/audit/print')) return undefined
      printed.push(method, JSON.parse(String(init?.body)))
      return new Response(null, { status: 204 })
    }
    window.history.replaceState(null, '', '/students?search=N1234567')
    mockApi({ signedIn: staff, routes: [print] })
    await renderApp('/')
    await screen.findByRole('link', { name: 'الوكلاء' }, slow)
    await act(async () => void window.dispatchEvent(new Event('beforeprint')))
    await waitFor(() => expect(printed).toEqual(['POST', { path: '/students' }]))
    window.history.replaceState(null, '', '/')
  })
})
