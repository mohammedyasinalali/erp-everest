import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { useDeleteProgram } from '../../programs/api'
import ProgramsCatalog from '../../programs/ProgramsCatalog'
import type { ProgramRow } from '../../programs/types'
import type { ImportResult } from '../../programs/api'
import ImportDialog from './ImportDialog'
import ProgramFormDialog from './ProgramFormDialog'

/**
 * The fees catalog for staff: everyone browses it and downloads PDFs like agents; those who keep it add, edit, delete
 * and import from Excel.
 */
export default function ProgramsPage() {
  const { t } = useTranslation()
  const mayKeep = can(useAuth().state.user, 'programs.manage')
  const [editing, setEditing] = useState<ProgramRow | 'new' | null>(null)
  const [deleting, setDeleting] = useState<ProgramRow | null>(null)
  const [importing, setImporting] = useState(false)
  const [done, setDone] = useState<ImportResult | null>(null)
  const [deleteProblem, setDeleteProblem] = useState<FormProblem | null>(null)
  const remove = useDeleteProgram()

  function openDelete(row: ProgramRow | null) {
    setDeleteProblem(null)
    setDeleting(row)
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('nav.programs')}</h1>
          <p>{t(mayKeep ? 'programs.staffSubtitle' : 'programs.browseSubtitle')}</p>
        </div>
        {mayKeep && (
          <div className="actions">
            <button type="button" className="btn" onClick={() => setImporting(true)}>
              {t('programs.import.open')}
            </button>
            <button type="button" className="btn primary" onClick={() => setEditing('new')}>
              + {t('programs.form.addTitle')}
            </button>
          </div>
        )}
      </div>

      {done && (
        <p className="notice" role="status">
          {t('programs.import.done', { created: done.created, updated: done.updated, skipped: done.skipped })}
        </p>
      )}

      <ProgramsCatalog
        rowActions={!mayKeep ? undefined : (row) => (
          <span className="program-actions">
            <button type="button" className="btn sm" aria-label={t('programs.editNamed', { name: row.name })} onClick={() => setEditing(row)}>
              {t('common.edit')}
            </button>
            <button type="button" className="btn sm danger" aria-label={t('programs.deleteNamed', { name: row.name })} onClick={() => openDelete(row)}>
              {t('common.delete')}
            </button>
          </span>
        )}
      />

      <ProgramFormDialog open={editing !== null} program={editing === 'new' || editing === null ? undefined : editing} onClose={() => setEditing(null)} />
      <ImportDialog
        open={importing}
        onClose={() => setImporting(false)}
        onDone={(result) => {
          setImporting(false)
          setDone(result)
        }}
      />
      <Dialog
        open={deleting !== null}
        title={t('programs.deleteTitle', { name: deleting?.name ?? '' })}
        subtitle={t('students.confirm.cannotUndo')}
        submitLabel={t('common.delete')}
        submitting={remove.isPending}
        problem={deleteProblem}
        danger
        onClose={() => openDelete(null)}
        onSubmit={() => {
          if (!deleting) return
          setDeleteProblem(null)
          // Keep the dialog open on failure so the error is seen and the delete can be retried.
          remove.mutate(deleting.id, { onSuccess: () => setDeleting(null), onError: (e) => setDeleteProblem({ text: t(e instanceof ApiError && e.code === 'in_use' ? 'programs.inUse' : e instanceof ApiError && e.code === 'in_agent_rates' ? 'programs.inAgentRates' : 'common.saveError') }) })
        }}
      />
    </>
  )
}
