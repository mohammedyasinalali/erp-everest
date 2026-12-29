import { act, fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { admin, agent, json, mockApi, renderApp } from '../test/utils'

const field = (name: string) => document.querySelector(`[name="${name}"]`)!

async function fill(current: string, next: string, confirm = next) {
  await screen.findByRole('button', { name: 'حفظ كلمة السر' })
  fireEvent.change(field('currentPassword'), { target: { value: current } })
  fireEvent.change(field('newPassword'), { target: { value: next } })
  fireEvent.change(field('confirmPassword'), { target: { value: confirm } })
  await act(async () => fireEvent.click(screen.getByRole('button', { name: 'حفظ كلمة السر' })))
}

describe('Changing password', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('forces a user with an admin-chosen password to change it first', async () => {
    const fetchMock = mockApi({ signedIn: { ...admin, mustChangePassword: true } })
    const { router } = await renderApp('/agents')

    expect(await screen.findByRole('heading', { name: 'اختار كلمة سر خاصة فيك' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/change-password')

    await fill('', 'short1', 'short2')
    expect(field('currentPassword')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(field('newPassword')).toHaveAccessibleDescription('10 أحرف على الأقل، فيها حرف إنجليزي صغير ورقم.')
    expect(field('confirmPassword')).toHaveAccessibleDescription('كلمتين السر الجداد مش متطابقين.')

    await fill('temp-password-1', 'temp-password-1')
    expect(field('newPassword')).toHaveAccessibleDescription('كلمة السر الجديدة لازم تكون غير الحالية.')
    expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/auth/change-password'))).toBe(false)

    await fill('temp-password-1', 'my-new-password-2')
    const call = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/auth/change-password'))!
    expect(JSON.parse(String(call[1]?.body))).toEqual({
      currentPassword: 'temp-password-1',
      newPassword: 'my-new-password-2',
    })
    expect(await screen.findByRole('link', { name: 'الوكلاء' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/')
  })

  it('says it under the current password when that is the wrong one', async () => {
    mockApi({
      signedIn: admin,
      routes: [(url) => (url.endsWith('/auth/change-password') ? json({ errors: { currentPassword: ['Incorrect password.'] } }, 400) : undefined)],
    })
    await renderApp('/change-password')
    await fill('not-my-password-1', 'my-new-password-2')
    expect(field('currentPassword')).toHaveAccessibleDescription('كلمة السر الحالية غلط.')
    expect(field('newPassword')).toBeValid()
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
