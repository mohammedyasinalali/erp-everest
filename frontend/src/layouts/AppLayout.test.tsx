import { act, fireEvent, screen, waitFor } from '@testing-library/react'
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

  it('labels the language switcher in the current language', async () => {
    mockApi({ signedIn: admin })
    await renderApp('/')
    expect(await screen.findByRole('group', { name: 'اللغة' })).toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Türkçe' })))
    expect(screen.getByRole('group', { name: 'Dil' })).toBeInTheDocument()
  })

  it('folds the menu behind a button on phones and closes it after picking a page', async () => {
    mockApi({ signedIn: admin })
    const { router } = await renderApp('/')
    const menu = await screen.findByRole('button', { name: 'القائمة' })
    const drawer = document.getElementById(menu.getAttribute('aria-controls')!)!
    expect(drawer).toContainElement(screen.getByRole('link', { name: 'الوكلاء' }))
    expect(menu).toHaveAttribute('aria-expanded', 'false')

    await act(async () => fireEvent.click(menu))
    expect(menu).toHaveAttribute('aria-expanded', 'true')
    await act(async () => fireEvent.click(screen.getByRole('link', { name: 'الوكلاء' })))
    await waitFor(() => expect(router.state.location.pathname).toBe('/agents'))
    await waitFor(() => expect(screen.getByRole('button', { name: 'القائمة' })).toHaveAttribute('aria-expanded', 'false'))
  })

  it('greets the user on the home page', async () => {
    mockApi({ signedIn: admin })
    await renderApp('/')
    expect(await screen.findByRole('heading', { name: /(صباح|مسا) الخير، محمد/ })).toBeInTheDocument()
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
    await waitFor(() => expect(router.state.location.pathname).toBe('/'))
  })
})
