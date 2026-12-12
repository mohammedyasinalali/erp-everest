import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, renderHook } from '@testing-library/react'
import type { ReactNode } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json } from '../test/utils'
import { useAddHoliday } from './api'

describe('Company calendar changes', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('refresh the leave screens, whose day counts depend on the calendar', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ id: 'h1', name: 'عيد', startsOn: '2027-03-20', endsOn: '2027-03-22' }, 201)))
    const client = new QueryClient()
    for (const key of [['calendar'], ['employees', 'sara'], ['employees', 'pending'], ['my-leave']]) client.setQueryData(key, {})
    const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>
    const { result } = renderHook(() => useAddHoliday(), { wrapper })

    await act(() => result.current.mutateAsync({ name: 'عيد', startsOn: '2027-03-20', endsOn: '2027-03-22' }))

    for (const key of [['calendar'], ['employees', 'sara'], ['employees', 'pending'], ['my-leave']])
      expect(client.getQueryState(key)?.isInvalidated, key.join('/')).toBe(true)
  })
})
