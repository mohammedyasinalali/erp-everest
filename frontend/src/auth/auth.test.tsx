import { act, fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import { admin, agent, json, mockApi, renderApp } from '../test/utils'

async function submitLogin(email = 'someone@everest.local', password = 'password-123') {
  fireEvent.change(await screen.findByLabelText('الإيميل'), { target: { value: email } })
  fireEvent.change(screen.getByLabelText('كلمة السر'), { target: { value: password } })
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'دخول' })))
}

describe('Authentication', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('sends visitors without a session to the login page', async () => {
    mockApi({ signedIn: null })
    const { router } = await renderApp('/agents')
    expect(await screen.findByRole('heading', { name: 'تسجيل الدخول' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })

  it('signs staff in and returns them to the page they asked for', async () => {
    const fetchMock = mockApi({ signedIn: null, loginResult: admin })
    const { router } = await renderApp('/agents')
    await submitLogin('admin@everest.local', 'secret-pass-1')

    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/agents')
    const [, init] = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/auth/login'))!
    expect(JSON.parse(String(init?.body))).toEqual({
      email: 'admin@everest.local',
      password: 'secret-pass-1',
      rememberMe: false,
    })
  })

  it('switches to the language the user prefers when they sign in', async () => {
    mockApi({ signedIn: null, loginResult: { ...admin, preferredLanguage: 'en' } })
    await renderApp('/agents')
    await submitLogin()
    expect(await screen.findByRole('link', { name: 'Agents' })).toBeInTheDocument()
    expect(document.documentElement).toHaveAttribute('dir', 'ltr')
  })

  it('keeps the language picked in this browser when the page reloads', async () => {
    mockApi({ signedIn: { ...admin, preferredLanguage: 'tr' } })
    await renderApp('/')
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(i18n.language).toBe('ar')
  })

  it('shows a clear message for a wrong password', async () => {
    mockApi({ signedIn: null, loginResult: { status: 401, code: 'invalid_credentials' } })
    await renderApp('/login')
    await submitLogin()
    expect(await screen.findByRole('alert')).toHaveTextContent('الإيميل أو كلمة السر غلط.')
    // Not under one of the two: that would say which emails have an account.
    expect(document.querySelector('[aria-invalid]')).toBeNull()
  })

  it('tells the user when the account is locked', async () => {
    mockApi({ signedIn: null, loginResult: { status: 401, code: 'locked_out' } })
    await renderApp('/login')
    await submitLogin()
    expect(await screen.findByRole('alert')).toHaveTextContent('جرّب بعد ربع ساعة')
  })

  it('sends agents to their portal, not the staff app', async () => {
    mockApi({ signedIn: null, loginResult: agent })
    const { router } = await renderApp('/agents')
    await submitLogin()

    expect(await screen.findByRole('heading', { name: 'أهلاً أحمد' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/portal')
    expect(screen.queryByRole('link', { name: 'الوكلاء' })).not.toBeInTheDocument()
  })

  it('keeps agents out of staff pages', async () => {
    mockApi({ signedIn: agent })
    const { router } = await renderApp('/agents')
    await screen.findByRole('link', { name: 'دفعات طلابي' })
    expect(router.state.location.pathname).toBe('/portal')
  })

  it('keeps staff out of the agent portal', async () => {
    mockApi({ signedIn: admin })
    const { router } = await renderApp('/portal/commissions')
    await screen.findByRole('link', { name: 'الوكلاء' })
    expect(router.state.location.pathname).toBe('/')
  })

  it('signs out back to the login page', async () => {
    mockApi({ signedIn: admin })
    const { router } = await renderApp('/')
    const target = await screen.findByRole('button', { name: 'خروج' })
    await act(async () => fireEvent.click(target))
    expect(await screen.findByRole('heading', { name: 'تسجيل الدخول' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })

  it('forgets everything loaded for the user who signs out', async () => {
    mockApi({ signedIn: admin })
    const { queryClient } = await renderApp('/')
    const target = await screen.findByRole('button', { name: 'خروج' })
    expect(queryClient.getQueryCache().getAll().length).toBeGreaterThan(0)
    await act(async () => fireEvent.click(target))
    await screen.findByRole('heading', { name: 'تسجيل الدخول' })
    // The sign-in page loads the company logo again: it belongs to no one.
    expect(queryClient.getQueryCache().getAll().filter((q) => q.queryKey[0] !== 'company')).toHaveLength(0)
  })

  it('goes to the login page when the session has expired', async () => {
    mockApi({
      signedIn: admin,
      routes: [(url) => (url.endsWith('/api/dashboard') ? json({ title: 'Unauthorized' }, 401) : undefined)],
    })
    const { router } = await renderApp('/')
    expect(await screen.findByRole('heading', { name: 'تسجيل الدخول' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })

  it('goes to change the password when the server asks for it', async () => {
    mockApi({
      signedIn: admin,
      routes: [
        (url) =>
          url.endsWith('/api/dashboard') ? json({ title: 'Forbidden', code: 'password_change_required' }, 403) : undefined,
      ],
    })
    const { router } = await renderApp('/')
    await vi.waitFor(() => expect(router.state.location.pathname).toBe('/change-password'))
  })
})
