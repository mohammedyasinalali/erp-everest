import { act, fireEvent, render, screen } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import { routes } from '../router'

function renderAt(path: string) {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  return render(<RouterProvider router={router} />)
}

describe('AppLayout', () => {
  beforeEach(async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('Healthy'))))
    await act(() => i18n.changeLanguage('ar'))
  })

  afterEach(() => vi.unstubAllGlobals())

  it('defaults to Arabic and right-to-left', () => {
    renderAt('/')
    expect(document.documentElement.dir).toBe('rtl')
    expect(screen.getByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
  })

  it('switches to English and left-to-right', async () => {
    renderAt('/')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'English' })))
    expect(document.documentElement.dir).toBe('ltr')
    expect(document.documentElement.lang).toBe('en')
    expect(screen.getByRole('link', { name: 'Agents' })).toBeInTheDocument()
  })

  it('switches to Turkish', async () => {
    renderAt('/')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Türkçe' })))
    expect(document.documentElement.lang).toBe('tr')
    expect(screen.getByRole('link', { name: 'Acenteler' })).toBeInTheDocument()
  })

  it('shows the server as online when the health check passes', async () => {
    renderAt('/')
    expect(await screen.findByText('شغّال')).toBeInTheDocument()
  })
})
