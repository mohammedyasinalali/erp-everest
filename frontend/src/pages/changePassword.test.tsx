import { act, fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, agent, mockApi, renderApp } from '../test/utils'

async function fill(current: string, next: string, confirm = next) {
  fireEvent.change(await screen.findByLabelText(/كلمة السر (المؤقتة|الحالية)/), { target: { value: current } })
  fireEvent.change(screen.getByLabelText('كلمة السر الجديدة'), { target: { value: next } })
  fireEvent.change(screen.getByLabelText('أعد كتابة كلمة السر الجديدة'), { target: { value: confirm } })
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حفظ كلمة السر' })))
}

describe('Changing password', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('forces a user with an admin-chosen password to change it first', async () => {
    const fetchMock = mockApi({ signedIn: { ...admin, mustChangePassword: true } })
    const { router } = await renderApp('/agents')

    expect(await screen.findByRole('heading', { name: 'اختار كلمة سر خاصة فيك' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/change-password')

    await fill('temp-password-1', 'short1')
    expect(screen.getByRole('alert')).toHaveTextContent('10 أحرف على الأقل')

    await fill('temp-password-1', 'my-new-password-2', 'my-new-password-3')
    expect(screen.getByRole('alert')).toHaveTextContent('مش متطابقين')

    await fill('temp-password-1', 'my-new-password-2')
    const call = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/auth/change-password'))!
    expect(JSON.parse(String(call[1]?.body))).toEqual({
      currentPassword: 'temp-password-1',
      newPassword: 'my-new-password-2',
    })
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/')
  })

  it('sends a forced agent to the portal after the change', async () => {
    mockApi({ signedIn: { ...agent, mustChangePassword: true } })
    const { router } = await renderApp('/portal')
    await fill('temp-password-1', 'agent-own-pass-4')
    await screen.findByRole('heading', { name: 'أهلاً أحمد' })
    expect(router.state.location.pathname).toBe('/portal')
  })

  it('can be opened any time from the user card', async () => {
    mockApi({ signedIn: admin })
    const { router } = await renderApp('/')
    const link = await screen.findByRole('link', { name: 'تغيير كلمة السر' })
    await act(async () => fireEvent.click(link))
    expect(router.state.location.pathname).toBe('/change-password')
    expect(screen.getByRole('heading', { name: 'تغيير كلمة السر' })).toBeInTheDocument()
    expect(screen.getByLabelText('كلمة السر الحالية')).toBeInTheDocument()
  })
})
