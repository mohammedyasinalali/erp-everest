import { useState } from 'react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { templateUrl, useApplyImport, usePreviewImport, type ImportResult } from '../../programs/api'

const actionPill = { new: 'info', update: 'warn', unchanged: 'muted', error: 'rejected' } as const

/** Why the file wasn't taken: about the file itself when the API says so. */
function importProblem(err: unknown, t: TFunction): FormProblem {
  const code = err instanceof ApiError ? err.code : undefined
  return code === 'too_big' || code === 'too_many_rows' || code === 'bad_file'
    ? { fields: { file: t(`programs.import.errors.${code}`) } }
    : { text: t('common.saveError') }
}

/** Upload an Excel file in the template, see what would change, then apply. Nothing is deleted. */
export default function ImportDialog({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: (result: ImportResult) => void }) {
  const { t } = useTranslation()
  const preview = usePreviewImport()
  const apply = useApplyImport()
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setFile(null)
      setProblem(null)
      preview.reset()
    }
  }

  const fail = (err: unknown) => setProblem(importProblem(err, t))

  function choose(next: File | null) {
    setFile(next)
    setProblem(null)
    if (next) preview.mutate(next, { onError: fail })
  }

  const p = preview.data
  const count = p ? p.new + p.updated : 0

  return (
    <Dialog
      open={open}
      title={t('programs.import.title')}
      submitLabel={t('programs.import.apply', { count })}
      submitting={preview.isPending || apply.isPending}
      check={() => ({ file: file ? p && count === 0 && t('programs.import.nothing') : t('form.needsFile') })}
      problem={problem}
      onSubmit={() => {
        if (!file) return
        // The preview failed: try it again, there's nothing to apply yet.
        if (!p) choose(file)
        else apply.mutate(file, { onSuccess: onDone, onError: fail })
      }}
      onClose={onClose}
    >
      <p className="muted" style={{ marginTop: 0 }}>
        {t('programs.import.explain')}{' '}
        <a href={templateUrl} download>
          {t('programs.import.template')}
        </a>
      </p>
      <label className="field">
        <span>{t('programs.import.file')}</span>
        <input name="file" type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={(e) => choose(e.target.files?.[0] ?? null)} />
      </label>
      {preview.isPending && <p className="muted">{t('common.loading')}</p>}
      {p && (
        <>
          <p role="status">{t('programs.import.summary', { new: p.new, updated: p.updated, unchanged: p.unchanged, errors: p.errors })}</p>
          {p.newUniversities.length > 0 && (
            <p className="notice">{t('programs.import.newUniversities', { names: p.newUniversities.join('، ') })}</p>
          )}
          <div className="table-wrap import-preview">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('programs.import.row')}</th>
                  <th>{t('programs.import.what')}</th>
                  <th>{t('programs.filter.university')}</th>
                  <th>{t('programs.import.details')}</th>
                </tr>
              </thead>
              <tbody>
                {p.rows
                  .filter((r) => r.action !== 'unchanged')
                  .map((r) => (
                    <tr key={r.row}>
                      <td>{r.row}</td>
                      <td>
                        <span className={`pill ${actionPill[r.action]}`}>{t(`programs.import.actions.${r.action}`)}</span>
                      </td>
                      <td dir="auto">{r.university}</td>
                      <td dir="auto">
                        {r.program && <div>{r.program}</div>}
                        {r.changes.map((c) => (
                          <div key={c} className="muted">
                            {c}
                          </div>
                        ))}
                        {r.error && <div className="danger-text">{r.error}</div>}
                      </td>
                    </tr>
                  ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Dialog>
  )
}
