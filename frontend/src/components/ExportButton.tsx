import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { can } from '../auth/types'
import { api } from '../lib/api'
import { saveBlob } from '../lib/download'
import { todayIso } from '../lib/format'

/** Downloads the table on screen, with its filters, as an Excel file: only for whoever may export (R11-04). */
export default function ExportButton({ table, params }: { table: 'students' | 'agents' | 'applications'; params: Record<string, string | undefined> }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const download = useMutation({
    mutationFn: async () => {
      const query = new URLSearchParams({ lang: i18n.language })
      for (const [name, value] of Object.entries(params)) if (value?.trim()) query.set(name, value.trim())
      saveBlob(await api.blob(`/exports/${table}.xlsx?${query}`), `everest-${table}-${todayIso()}.xlsx`)
    },
  })
  if (!can(state.user, 'data.export')) return null
  return (
    <>
      <button type="button" className="btn" disabled={download.isPending} onClick={() => download.mutate()}>
        {t('common.exportExcel')}
      </button>
      {download.isError && (
        <small className="notice" role="alert">
          {t('common.exportFailed')}
        </small>
      )}
    </>
  )
}
