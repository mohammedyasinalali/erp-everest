import { waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, mockApi, renderApp, staff } from '../test/utils'
import type { CurrentUser } from './types'

describe('Pages behind a permission', () => {
  afterEach(() => vi.unstubAllGlobals())

  it.each([
    '/treasury',
    '/treasury/obligations',
    '/payroll',
    '/payroll/approvals',
    '/management',
    '/reports',
    '/partners',
    '/commissions',
    '/grants',
    '/services',
    '/sales',
    '/audit',
    '/imports',
  ])('sends someone without the permission from %s to the home page', async (path) => {
    mockApi({ signedIn: staff, routes: [(url) => (url.includes('/api/auth/') ? undefined : json([]))] })
    const { router } = await renderApp(path)
    await waitFor(() => expect(router.state.location.pathname).toBe('/'))
  })

  it('opens the page for someone holding the permission, lent by a delegation too', async () => {
    const auditor: CurrentUser = { ...staff, permissions: ['audit.view'], delegatedPermissions: ['audit.view'] }
    mockApi({ signedIn: auditor, routes: [(url) => (url.includes('/api/auth/') ? undefined : json({ items: [], total: 0 }))] })
    const { router } = await renderApp('/audit')
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(router.state.location.pathname).toBe('/audit')
  })
})
