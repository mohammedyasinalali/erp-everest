import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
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

  it('names the file a download took and opens the record it belongs to', async () => {
    const taken: Route = (url) =>
      url.includes('/api/audit?')
        ? json({
            items: [
              line('1', 'download', 'Student', 's1', { file: 'scan.pdf', paper: 'Passport', label: 'أحمد علي · EV-000123' }),
              line('2', 'download', 'Obligation', 'o1', { file: 'tafwid.pdf', paper: 'Authorization', label: 'شركة النور' }),
              line('3', 'view', 'Treasury', null),
              line('4', 'view', 'PayrollMonth', '2026-11'),
            ],
            hasMore: false,
          })
        : undefined
    // Someone given the log alone: the treasury and the payroll stay closed to them, so nothing opens there.
    mockApi({ signedIn: { ...staff, permissions: ['audit.view'] }, routes: [taken] })
    await renderApp('/audit')
    const student = (await screen.findByText(/أحمد علي · EV-000123/, undefined, slow)).closest('tr')!
    expect(student).toHaveTextContent('طالب')
    expect(student).toHaveTextContent('file: scan.pdf · paper: Passport')
    expect(student).not.toHaveTextContent('label:')
    expect(within(student).getByRole('link', { name: 'افتح' })).toHaveAttribute('href', '/students/s1')
    const debt = screen.getByText(/شركة النور/).closest('tr')!
    expect(within(debt).queryByRole('link')).toBeNull()
    expect(screen.queryAllByRole('link', { name: 'افتح' })).toHaveLength(1)
  })

  it('opens the screens behind a line for a reader who may, and narrows the log by account and by record', async () => {
    const asked: string[] = []
    const routes: Route = (url) => {
      if (url.endsWith('/api/audit/accounts'))
        return json([
          { id: 'u1', name: 'سارة', position: 'Deputy', agent: false, active: true },
          { id: 'u2', name: 'خالد', position: 'FinanceOfficer', agent: false, active: false },
          { id: 'u3', name: 'مكتب الشام', position: null, agent: true, active: true },
        ])
      if (!url.includes('/api/audit?')) return undefined
      asked.push(url.slice(url.indexOf('?') + 1))
      return json({
        items: [
          line('1', 'update', 'Student', 's1', { Phone: ['1', '2'] }),
          line('2', 'view', 'Treasury', null),
          line('3', 'view', 'PayrollMonth', '2026-11'),
          line('4', 'create', 'PayrollMonth', '0199-record-id'),
          line('5', 'view', 'DailyReport', '2026-11-15'),
        ],
        hasMore: false,
      })
    }
    mockApi({ signedIn: admin, routes: [routes] })
    await renderApp('/audit')
    const row = async (text: string) => (await screen.findByText(text, { selector: 'td' }, slow)).closest('tr')!
    expect(within(await row('الخزينة')).getByRole('link', { name: 'افتح' })).toHaveAttribute('href', '/treasury')
    // A view carries the page's own key, a month or a day; the record saved under the same name has an id that opens nothing.
    expect(screen.getAllByRole('link', { name: 'افتح' }).map((a) => a.getAttribute('href'))).toEqual(['/students/s1', '/treasury', '/payroll?month=2026-11', '/reports/2026-11-15'])

    // By account: employees, then agents' accounts; a stopped one is still there, since its lines stay.
    const account = screen.getByLabelText('الحساب')
    await screen.findByRole('option', { name: 'خالد (موقوف)' }, slow)
    expect(within(account).getByRole('group', { name: 'حسابات الوكلاء' })).toHaveTextContent('مكتب الشام')
    fireEvent.change(account, { target: { value: 'u2' } })
    await waitFor(() => expect(asked.at(-1)).toBe('page=1&userId=u2'))

    // By record: from a line to everything that happened to its record, and back.
    fireEvent.click(within(await row('تعديل')).getByRole('button', { name: 'حركاته' }))
    await waitFor(() => expect(asked.at(-1)).toBe('page=1&userId=u2&entityType=Student&entityId=s1'))
    expect(await screen.findByText(/معروض نشاط سجل واحد بس: طالب/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'حركاته' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'اعرض الكل' }))
    await waitFor(() => expect(asked.at(-1)).toBe('page=1&userId=u2'))

    // By the kind of record alone.
    fireEvent.change(screen.getByLabelText('على شو'), { target: { value: 'Grant' } })
    await waitFor(() => expect(asked.at(-1)).toBe('page=1&userId=u2&entityType=Grant'))
  })

  it('offers a kind of record once though the log writes it under two names, and asks for its lines by one', async () => {
    const asked: string[] = []
    const routes: Route = (url) => {
      if (url.endsWith('/api/audit/accounts')) return json([])
      if (!url.includes('/api/audit?')) return undefined
      asked.push(url.slice(url.indexOf('?') + 1))
      return json({
        items: [line('1', 'update', 'StudentApplication', 'a1', { Stage: ['Draft', 'Submitted'] }), line('2', 'create', 'StoredFile', 'f1')],
        hasMore: false,
      })
    }
    mockApi({ signedIn: admin, routes: [routes] })
    await renderApp('/audit?entityType=StudentApplication')
    // Saving writes an application as StudentApplication and opening it as Application: one kind to whoever reads the log.
    const kinds = await screen.findByLabelText('على شو', undefined, slow)
    expect(within(kinds).getAllByRole('option', { name: 'طلب' })).toHaveLength(1)
    expect(within(kinds).getAllByRole('option', { name: 'ملف' })).toHaveLength(1)
    expect(kinds).toHaveValue('Application')
    const row = (await screen.findByText('تعديل', { selector: 'td' }, slow)).closest('tr')!
    fireEvent.click(within(row).getByRole('button', { name: 'حركاته' }))
    await waitFor(() => expect(asked.at(-1)).toBe('page=1&entityType=Application&entityId=a1'))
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
