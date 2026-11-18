import { act, fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, mockApi, renderApp, staff } from '../test/utils'

describe('Staff app shell', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('defaults to Arabic and right-to-left', async () => {
    mockApi({ signedIn: admin })
    await renderApp('/')
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(document.documentElement.dir).toBe('rtl')
  })

  it('switches to English and left-to-right', async () => {
    mockApi({ signedIn: admin })
    await renderApp('/')
    const target = await screen.findByRole('button', { name: 'English' })
    await act(async () => fireEvent.click(target))
    expect(document.documentElement.dir).toBe('ltr')
    expect(document.documentElement.lang).toBe('en')
    expect(screen.getByRole('link', { name: 'Agents' })).toBeInTheDocument()
  })

  it('switches to Turkish', async () => {
    mockApi({ signedIn: admin })
    await renderApp('/')
    const target = await screen.findByRole('button', { name: 'Türkçe' })
    await act(async () => fireEvent.click(target))
    expect(document.documentElement.lang).toBe('tr')
    expect(screen.getByRole('link', { name: 'Acenteler' })).toBeInTheDocument()
  })

  it('greets the user and shows the server as online', async () => {
    mockApi({ signedIn: admin })
    await renderApp('/')
    expect(await screen.findByRole('heading', { name: 'أهلاً محمد' })).toBeInTheDocument()
    expect(await screen.findByText('شغّال')).toBeInTheDocument()
  })

  it('shows the users page link to admins only', async () => {
    mockApi({ signedIn: admin })
    const { unmount } = await renderApp('/')
    expect(await screen.findByRole('link', { name: 'المستخدمين' })).toBeInTheDocument()
    unmount()

    mockApi({ signedIn: staff })
    await renderApp('/')
    await screen.findByRole('link', { name: 'الوكلاء' })
    expect(screen.queryByRole('link', { name: 'المستخدمين' })).not.toBeInTheDocument()
  })

  it('sends staff away from the admin-only users page', async () => {
    mockApi({ signedIn: staff })
    const { router } = await renderApp('/users')
    await screen.findByRole('link', { name: 'الوكلاء' })
    expect(router.state.location.pathname).toBe('/')
  })
})
