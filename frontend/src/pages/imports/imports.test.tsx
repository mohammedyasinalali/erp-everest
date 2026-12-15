import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { ImportBatchDetail, ImportBatchRow, ImportPreview } from '../../imports/api'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const batch: ImportBatchRow = {
  id: 'b1',
  kind: 'Students',
  fileName: 'YEARLY_STUDENT_DATA.xlsx',
  sheet: 'STUDENTS',
  importedBy: 'محمد',
  importedAt: '2026-12-15T09:00:00Z',
  created: 1,
  matched: 1,
  alreadyImported: 0,
  review: 1,
}

const preview: ImportPreview = {
  fileName: 'YEARLY_STUDENT_DATA.xlsx',
  sheet: 'STUDENTS',
  new: 1,
  matched: 1,
  alreadyImported: 0,
  review: 1,
  importedBefore: null,
  rows: [
    { row: 3, legacyCode: 'ST-1', name: 'طالب أول', passport: 'N100001', nationality: 'سوريا', birthDate: null, outcome: 'New', reason: null, studentCode: null },
    { row: 4, legacyCode: 'ST-2', name: 'طالب ثاني', passport: 'N100002', nationality: 'سوريا', birthDate: null, outcome: 'Matched', reason: null, studentCode: 'STU-000007' },
    { row: 5, legacyCode: 'ST-3', name: 'طالب ثالث', passport: 'N100003', nationality: 'Atlantis', birthDate: null, outcome: 'Review', reason: 'unknown_country', studentCode: null },
  ],
}

const detail: ImportBatchDetail = {
  batch,
  reviewRows: [{ row: 5, legacyCode: 'ST-3', reason: 'unknown_country', values: { 'Student ID': 'ST-3', Nationality: 'Atlantis' } }],
}

type Call = { url: string; method: string }

function routes(calls: Call[], options: { imported?: boolean; previewBody?: ImportPreview; previewStatus?: number } = {}): Route[] {
  let imported = options.imported ?? false
  return [
    (url, method) => {
      if (!url.includes('/api/imports')) return undefined
      calls.push({ url, method })
      if (url.endsWith('/imports/students/preview')) {
        return options.previewStatus
          ? json({ title: 'x', code: 'sheet_missing' }, options.previewStatus)
          : json(options.previewBody ?? preview)
      }
      if (url.endsWith('/imports/students') && method === 'POST') {
        imported = true
        return json(detail, 201)
      }
      if (url.endsWith('/imports/b1')) return json(detail)
      if (url.endsWith('/imports')) return json(imported ? [batch] : [])
      return undefined
    },
  ]
}

const xlsx = () => new File(['xlsx'], 'YEARLY_STUDENT_DATA.xlsx', { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' })

async function chooseFile() {
  const input = document.querySelector('input[type=file]')!
  await act(async () => fireEvent.change(input, { target: { files: [xlsx()] } }))
}

describe('data import', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('previews each row, imports, and shows the rows set aside', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls) })
    await renderApp('/imports')
    expect(await screen.findByText('لم يُستورد أي ملف بعد.', {}, slow)).toBeInTheDocument()

    await chooseFile()
    expect(await screen.findByText(/جديد: 1 · مطابق لطالب موجود: 1/, {}, slow)).toBeInTheDocument()
    expect(screen.getByText('الجنسية غير معروفة، فلا نعرف بلد الجواز')).toBeInTheDocument()
    expect(screen.getByText('STU-000007')).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'استورد 2 سطراً' })))
    expect(await screen.findByText(/تم الاستيراد: 1 طالب جديد، 1 رُبطوا/, {}, slow)).toBeInTheDocument()
    expect(calls.some((c) => c.method === 'POST' && c.url.endsWith('/imports/students'))).toBe(true)

    const review = await screen.findByRole('region', { name: 'سطور تنتظر المراجعة' }, slow)
    expect(within(review).getByText(/Nationality: Atlantis/)).toBeInTheDocument()
    expect(await screen.findByText('YEARLY_STUDENT_DATA.xlsx', { selector: 'td' }, slow)).toBeInTheDocument()
  })

  it('refuses a file that was already imported', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, { imported: true, previewBody: { ...preview, importedBefore: batch } }) })
    await renderApp('/imports')
    await screen.findByRole('heading', { name: 'استيراد البيانات', level: 1 }, slow)
    await chooseFile()
    expect(await screen.findByText(/ولا يمكن استيراده مرة ثانية/, {}, slow)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'استورد 2 سطراً' })).toBeDisabled()
  })

  it('explains a file without the students sheet', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: admin, routes: routes(calls, { previewStatus: 400 }) })
    await renderApp('/imports')
    await screen.findByRole('heading', { name: 'استيراد البيانات', level: 1 }, slow)
    await chooseFile()
    expect(await screen.findByText('لا توجد في الملف ورقة باسم STUDENTS.', {}, slow)).toBeInTheDocument()
  })

  it('is only in the menu for whoever may import', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    const { unmount } = await renderApp('/')
    expect(await screen.findByRole('link', { name: 'استيراد البيانات' }, slow)).toBeInTheDocument()
    unmount()
    vi.unstubAllGlobals()

    mockApi({ signedIn: staff, routes: routes([]) })
    await renderApp('/')
    await waitFor(() => expect(screen.getByRole('link', { name: 'الرئيسية' })).toBeInTheDocument(), slow)
    expect(screen.queryByRole('link', { name: 'استيراد البيانات' })).not.toBeInTheDocument()
  })
})
