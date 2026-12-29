import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { admin, json, mockApi, renderApp, staff, type Route } from '../test/utils'

const { createObjectURL, revokeObjectURL } = URL

describe('Export to Excel (R11-04)', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
    // jsdom can't follow a download link.
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
  })
  afterEach(() => {
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
    Object.assign(URL, { createObjectURL, revokeObjectURL })
  })

  const students: Route = (url) => (url.includes('/api/students?') ? json([]) : undefined)
  const button = { name: 'تصدير Excel' }

  it('downloads the filtered table', async () => {
    const asked: string[] = []
    mockApi({
      signedIn: admin,
      routes: [
        students,
        (url) => {
          if (!url.includes('/api/exports/')) return undefined
          asked.push(url)
          return new Response('x', { status: 200 })
        },
      ],
    })
    await renderApp('/students')
    const start = await screen.findByRole('button', button)
    fireEvent.click(screen.getByRole('button', { name: 'إجوا مباشرة' }))
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: ' ليلى ' } })
    await act(async () => fireEvent.click(start))
    await waitFor(() => expect(asked).toHaveLength(1))
    const query = new URL(asked[0], 'http://x').searchParams
    expect(Object.fromEntries(query)).toEqual({ lang: 'ar', filter: 'Direct', search: 'ليلى' })
    await waitFor(() => expect(URL.createObjectURL).toHaveBeenCalled())
  })

  it('says when the file fails', async () => {
    mockApi({ signedIn: admin, routes: [students] })
    await renderApp('/students')
    const start = await screen.findByRole('button', button)
    await act(async () => fireEvent.click(start))
    expect(await screen.findByRole('alert')).toHaveTextContent('ما قدرنا نجهّز الملف')
  })

  it("isn't shown without the permission", async () => {
    mockApi({ signedIn: staff, routes: [students] })
    await renderApp('/students')
    await screen.findByRole('searchbox')
    expect(screen.queryByRole('button', button)).not.toBeInTheDocument()
  })
})
