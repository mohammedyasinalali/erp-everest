import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }
const hr = { ...staff, position: 'Employee' as const, permissions: ['departures.open' as const] }

describe('Starting a departure with the permission given for it', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lets its holder choose the employee and start, without the employees pages', async () => {
    const calls: { url: string; body: unknown }[] = []
    let people = [
      { id: 'sara', name: 'سارة الأحمد', department: 'Admissions', hiredOn: '2024-03-01' },
      { id: 'omar', name: 'عمر حداد', department: 'Finance', hiredOn: '2023-01-15' },
    ]
    const routes: Route[] = [
      (url, method, init) => {
        if (method !== 'POST' || !url.endsWith('/employees/sara/departure')) return undefined
        calls.push({ url, body: JSON.parse(String(init?.body)) })
        people = people.filter((p) => p.id !== 'sara')
        return json({ id: 'd1' }, 201)
      },
      (url) => (url.endsWith('/departures/candidates') ? json(people) : undefined),
    ]
    mockApi({ signedIn: hr, routes })
    await renderApp('/departures/start')

    expect(await screen.findByRole('heading', { name: 'بدء مغادرة موظف' }, slow)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'بدء مغادرة موظف' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'الموظفين' })).not.toBeInTheDocument()

    const start = await screen.findByRole('button', { name: 'بدء إجراءات المغادرة: سارة الأحمد' }, slow)
    await act(async () => fireEvent.click(start))
    const dialog = screen.getByRole('dialog', { name: 'مغادرة سارة الأحمد' })
    fireEvent.change(within(dialog).getByLabelText('آخر يوم عمل'), { target: { value: '2026-12-31' } })
    fireEvent.change(within(dialog).getByLabelText('السبب'), { target: { value: 'استقالة' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'بدء إجراءات المغادرة' })))

    expect(calls).toEqual([{ url: '/api/employees/sara/departure', body: { lastDay: '2026-12-31', reason: 'استقالة' } }])
    expect(await screen.findByText('انفتحت إجراءات مغادرة سارة الأحمد وراحت للإدارة.', {}, slow)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'بدء إجراءات المغادرة: سارة الأحمد' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'بدء إجراءات المغادرة: عمر حداد' })).toBeInTheDocument()
  })

  it('sends anyone without the permission to the home page', async () => {
    let asked = false
    mockApi({
      signedIn: staff,
      routes: [
        (url) => {
          if (url.endsWith('/departures/candidates')) asked = true
          return undefined
        },
      ],
    })
    await renderApp('/departures/start')

    expect(await screen.findByRole('link', { name: 'المهام' }, slow)).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'بدء مغادرة موظف' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'بدء مغادرة موظف' })).not.toBeInTheDocument()
    expect(asked).toBe(false)
  })
})
