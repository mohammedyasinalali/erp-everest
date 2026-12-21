import { act, fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, json, mockApi, renderApp, staff, type Route } from '../test/utils'

async function submitLogin() {
  fireEvent.change(await screen.findByLabelText('الإيميل'), { target: { value: 'ceo@everest.local' } })
  fireEvent.change(screen.getByLabelText('كلمة السر'), { target: { value: 'secret-pass-1' } })
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'دخول' })))
}

describe('Two-step sign-in', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('asks for the authenticator code after the password, then signs in', async () => {
    const codes: unknown[] = []
    const secondStep: Route = (url, method, init) => {
      if (!url.endsWith('/auth/login/two-factor') || method !== 'POST') return undefined
      const body = JSON.parse(String(init?.body)) as { code: string }
      codes.push(body)
      return body.code === '123456' ? json(admin) : json({ title: 'x', code: 'invalid_code' }, 401)
    }
    mockApi({ signedIn: null, loginResult: { status: 401, code: 'two_factor_required' }, routes: [secondStep] })
    const { router } = await renderApp('/agents')
    await submitLogin()

    expect(await screen.findByRole('heading', { name: 'التحقق بخطوتين' })).toBeInTheDocument()
    const code = screen.getByLabelText('الكود')
    fireEvent.change(code, { target: { value: '000000' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تأكيد' })))
    expect(code).toHaveAccessibleDescription('الكود مو صحيح. جرّب كمان مرة.')

    fireEvent.change(code, { target: { value: '123456' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تأكيد' })))
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/agents')
    expect(codes).toEqual([
      { code: '000000', isRecoveryCode: false },
      { code: '123456', isRecoveryCode: false },
    ])
  })

  it('goes back to the password and says why when the second step took too long', async () => {
    const expired: Route = (url) => (url.endsWith('/auth/login/two-factor') ? json({ title: 'x', code: 'two_factor_expired' }, 401) : undefined)
    mockApi({ signedIn: null, loginResult: { status: 401, code: 'two_factor_required' }, routes: [expired] })
    await renderApp('/login')
    await submitLogin()
    fireEvent.change(await screen.findByLabelText('الكود'), { target: { value: '123456' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تأكيد' })))

    expect(screen.getByRole('heading', { name: 'تسجيل الدخول' })).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent('طوّلت شوي. سجّل دخولك من جديد.')
  })

  it('accepts a recovery code instead', async () => {
    const codes: unknown[] = []
    const secondStep: Route = (url, method, init) => {
      if (!url.endsWith('/auth/login/two-factor') || method !== 'POST') return undefined
      codes.push(JSON.parse(String(init?.body)))
      return json(admin)
    }
    mockApi({ signedIn: null, loginResult: { status: 401, code: 'two_factor_required' }, routes: [secondStep] })
    await renderApp('/login')
    await submitLogin()

    await act(async () => fireEvent.click(await screen.findByRole('button', { name: /كود استرجاع/ })))
    fireEvent.change(screen.getByLabelText('كود الاسترجاع'), { target: { value: 'abcde-12345' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'تأكيد' })))
    expect(codes).toEqual([{ code: 'abcde-12345', isRecoveryCode: true }])
  })

  it('sends management to set it up before anything else, and shows the recovery codes once', async () => {
    const setup: Route = (url, method) => {
      if (url.endsWith('/auth/two-factor/setup') && method === 'POST') {
        return json({ sharedKey: 'abcd efgh ijkl', authenticatorUri: 'otpauth://totp/Everest:ceo?secret=ABCDEFGHIJKL' })
      }
      if (url.endsWith('/auth/two-factor/enable') && method === 'POST') return json({ codes: ['code-one', 'code-two'] })
      return undefined
    }
    mockApi({ signedIn: { ...admin, twoFactorEnabled: false, mustSetUpTwoFactor: true }, routes: [setup] })
    const { router } = await renderApp('/agents')

    expect(await screen.findByRole('heading', { name: 'فعّل التحقق بخطوتين' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/two-factor')
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'ابدأ' })))
    expect(await screen.findByText('abcd efgh ijkl')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'افتح بتطبيق المصادقة' })).toHaveAttribute(
      'href',
      'otpauth://totp/Everest:ceo?secret=ABCDEFGHIJKL',
    )

    fireEvent.change(screen.getByLabelText('اكتب الكود اللي طلع بالتطبيق'), { target: { value: '123456' } })
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'فعّل' })))
    expect(await screen.findByText('code-one')).toBeInTheDocument()
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حفظتهم، كمّل' })))
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
  })

  it('shows the activity log and account pages only to positions allowed to use them', async () => {
    mockApi({ signedIn: staff, routes: [(url) => (url.includes('/api/agents') ? json([]) : undefined)] })
    await renderApp('/agents')
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'سجل النشاط' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'المستخدمين' })).not.toBeInTheDocument()
    // Adding agents is for management, market managers and the admissions manager.
    expect(screen.queryByRole('button', { name: /أضف وكيل/ })).not.toBeInTheDocument()
  })

  it('lets the CEO read the activity log', async () => {
    const log: Route = (url) =>
      url.includes('/api/audit')
        ? json({
            items: [
              {
                id: 'e1',
                at: '2026-12-13T10:00:00Z',
                userId: 'u2',
                userName: 'ملهم',
                userPosition: 'ArabMarketManager',
                action: 'update',
                entityType: 'Agent',
                entityId: 'ag1',
                details: { FullName: ['قبل', 'بعد'] },
                ipAddress: '10.0.0.1',
              },
            ],
            hasMore: false,
          })
        : undefined
    mockApi({ signedIn: admin, routes: [log] })
    await renderApp('/audit')
    expect(await screen.findByText('ملهم')).toBeInTheDocument()
    expect(screen.getByText('مدير السوق العربي')).toBeInTheDocument()
    expect(screen.getByText('FullName: قبل → بعد')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'افتح' })).toHaveAttribute('href', '/agents/ag1')
  })
})
