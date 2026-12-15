import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import {
  useImportBatch,
  useImports,
  useImportStudents,
  usePreviewStudents,
  type ImportOutcome,
} from '../../imports/api'
import { ApiError } from '../../lib/api'

const outcomePill: Record<ImportOutcome, string> = { New: 'info', Matched: 'warn', AlreadyImported: 'muted', Review: 'rejected' }
const knownErrors = ['bad_file', 'too_large', 'too_many_rows', 'sheet_missing', 'columns_missing', 'already_imported']

/**
 * Bringing the old Excel files in (CEO and deputy). Students first: choose the file, see what each row will do,
 * then import. Rows that need a person are kept as they were, with the reason, under the import.
 */
export default function ImportsPage() {
  const { t, i18n } = useTranslation()
  const preview = usePreviewStudents()
  const run = useImportStudents()
  const history = useImports()
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [openId, setOpenId] = useState<string | null>(null)
  const batch = useImportBatch(openId)
  const [inputKey, setInputKey] = useState(0)

  const time = new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' })

  function fail(err: unknown) {
    const code = err instanceof ApiError ? err.code : undefined
    setError(code && knownErrors.includes(code) ? t(`imports.errors.${code}`) : t('common.saveError'))
  }

  function choose(next: File | null) {
    setFile(next)
    setError(null)
    run.reset()
    preview.reset()
    if (next) preview.mutate(next, { onError: fail })
  }

  const p = preview.data
  const willChange = p ? p.new + p.matched : 0

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('imports.title')}</h1>
          <p>{t('imports.subtitle')}</p>
        </div>
      </div>

      <section className="card">
        <h2>{t('imports.students.title')}</h2>
        <p className="muted">{t('imports.students.explain')}</p>
        <label className="field">
          <span>{t('imports.file')}</span>
          <input
            key={inputKey}
            type="file"
            accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            onChange={(e) => choose(e.target.files?.[0] ?? null)}
          />
        </label>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        {preview.isPending && <p className="muted">{t('common.loading')}</p>}

        {run.data && (
          <p className="notice" role="status">
            {t('imports.done', { created: run.data.batch.created, matched: run.data.batch.matched, review: run.data.batch.review })}
          </p>
        )}

        {p && !run.data && (
          <>
            <p role="status">
              {t('imports.summary', { new: p.new, matched: p.matched, already: p.alreadyImported, review: p.review })}
            </p>
            {p.importedBefore && (
              <p className="notice" role="alert">
                {t('imports.importedBefore', { when: time.format(new Date(p.importedBefore.importedAt)) })}
              </p>
            )}
            <div style={{ display: 'flex', gap: 8, margin: '12px 0' }}>
              <button
                type="button"
                className="btn primary"
                disabled={!file || willChange === 0 || p.importedBefore !== null || run.isPending}
                onClick={() => {
                  if (!file) return
                  run.mutate(file, {
                    onSuccess: (done) => {
                      setOpenId(done.batch.id)
                      setInputKey((k) => k + 1)
                    },
                    onError: fail,
                  })
                }}
              >
                {t('imports.apply', { count: willChange })}
              </button>
              <button type="button" className="btn" onClick={() => { choose(null); setInputKey((k) => k + 1) }}>
                {t('common.cancel')}
              </button>
            </div>
            <div className="table-wrap import-preview">
              <table className="data">
                <thead>
                  <tr>
                    <th>{t('imports.cols.row')}</th>
                    <th>{t('imports.cols.outcome')}</th>
                    <th>{t('imports.cols.oldId')}</th>
                    <th>{t('imports.cols.name')}</th>
                    <th className="hide-sm">{t('imports.cols.passport')}</th>
                    <th className="hide-sm">{t('imports.cols.nationality')}</th>
                  </tr>
                </thead>
                <tbody>
                  {p.rows.map((r) => (
                    <tr key={r.row}>
                      <td>{r.row}</td>
                      <td>
                        <span className={`pill ${outcomePill[r.outcome]}`}>{t(`imports.outcomes.${r.outcome}`)}</span>
                        {r.reason && <div className="danger-text">{t(`imports.reasons.${r.reason}`, { defaultValue: r.reason })}</div>}
                        {r.studentCode && <div className="muted">{r.studentCode}</div>}
                      </td>
                      <td dir="ltr">{r.legacyCode}</td>
                      <td dir="auto">{r.name}</td>
                      <td className="hide-sm" dir="ltr">{r.passport}</td>
                      <td className="hide-sm" dir="auto">{r.nationality}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
      </section>

      <section className="card">
        <h2>{t('imports.history')}</h2>
        <QueryState query={history}>
          {(batches) =>
            batches.length === 0 ? (
              <p className="empty">{t('imports.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('imports.cols.when')}</th>
                      <th>{t('imports.cols.file')}</th>
                      <th className="hide-sm">{t('imports.cols.by')}</th>
                      <th>{t('imports.cols.counts')}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {batches.map((b) => (
                      <tr key={b.id}>
                        <td>{time.format(new Date(b.importedAt))}</td>
                        <td dir="auto">{b.fileName}</td>
                        <td className="hide-sm">{b.importedBy}</td>
                        <td>{t('imports.counts', { created: b.created, matched: b.matched, review: b.review })}</td>
                        <td>
                          {b.review > 0 && (
                            <button type="button" className="link-btn" onClick={() => setOpenId(openId === b.id ? null : b.id)}>
                              {openId === b.id ? t('imports.hideReview') : t('imports.showReview', { count: b.review })}
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>

      {openId && batch.data && batch.data.reviewRows.length > 0 && (
        <section className="card" aria-label={t('imports.reviewTitle')}>
          <h2>{t('imports.reviewTitle')}</h2>
          <p className="muted">{t('imports.reviewHint', { file: batch.data.batch.fileName })}</p>
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('imports.cols.row')}</th>
                  <th>{t('imports.cols.reason')}</th>
                  <th>{t('imports.cols.values')}</th>
                </tr>
              </thead>
              <tbody>
                {batch.data.reviewRows.map((r) => (
                  <tr key={r.row}>
                    <td>{r.row}</td>
                    <td>{t(`imports.reasons.${r.reason}`, { defaultValue: r.reason })}</td>
                    <td dir="auto">
                      {Object.entries(r.values)
                        .map(([k, v]) => `${k}: ${v}`)
                        .join(' · ')}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </>
  )
}
