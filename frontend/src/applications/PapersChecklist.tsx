import { useState, type DragEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../agents/api'
import { useAuth } from '../auth/context'
import { mayWorkOnStudentFile } from '../auth/types'
import { ApiError } from '../lib/api'
import { formatSize } from '../lib/files'
import { formatDate } from '../lib/format'
import { useRemoveStudentFile } from './api'
import { missingPapers, optionalPapers, requiredPapers } from './papers'
import type { RegisteredStudent, StudentFile, StudentFileKind } from './types'
import { usePaperUpload } from './usePaperUpload'

/** The papers as a list to tick off: each one is uploaded on its own the moment it is picked. */
export default function PapersChecklist({
  student,
  kinds,
  base,
  required = false,
}: {
  student: RegisteredStudent
  kinds: StudentFileKind[]
  base: string
  required?: boolean
}) {
  return (
    <ul className="papers">
      {kinds.map((kind) => (
        <PaperRow
          key={kind}
          kind={kind}
          base={base}
          required={required}
          files={student.files.filter((f) => f.kind === kind)}
          onFile={student.papersOnFile.includes(kind)}
        />
      ))}
    </ul>
  )
}

function PaperRow({
  kind,
  files,
  onFile,
  base,
  required,
}: {
  kind: StudentFileKind
  files: StudentFile[]
  onFile: boolean
  base: string
  required: boolean
}) {
  const { t, i18n } = useTranslation()
  const mayAdd = mayWorkOnStudentFile(useAuth().state.user)
  const { accept, send, error, setError, pending } = usePaperUpload(base, kind)
  const remove = useRemoveStudentFile(base)
  const [over, setOver] = useState(false)
  const name = t(`applications.paperKinds.${kind}`)
  const done = files.length > 0 || onFile

  function onDrop(e: DragEvent) {
    e.preventDefault()
    setOver(false)
    if (mayAdd) send(e.dataTransfer.files?.[0])
  }

  function onRemove(file: StudentFile) {
    setError(null)
    remove.mutate(file.id, {
      onError: (err) =>
        setError(
          err instanceof ApiError && err.code === 'admissions_only'
            ? t('applications.papersList.removeNotYours')
            : err instanceof ApiError && err.code === 'has_applications'
              ? t('applications.papersList.removeLate')
              : t('common.saveError'),
        ),
    })
  }

  return (
    <li
      className={`paper ${done ? 'done' : ''} ${over ? 'over' : ''}`}
      onDragOver={(e) => {
        e.preventDefault()
        setOver(mayAdd)
      }}
      onDragLeave={() => setOver(false)}
      onDrop={onDrop}
    >
      <span className="paper-mark" aria-hidden="true">
        {done ? '✓' : ''}
      </span>
      <div className="paper-main">
        <b>{name}</b>{' '}
        {!done && required && <span className="pill warn">{t('applications.papersList.missing')}</span>}
        {files.map((f) => (
          <small key={f.id} className="paper-file">
            <a href={fileUrl(f.file.id)} target="_blank" rel="noreferrer" dir="ltr">
              {f.file.fileName}
            </a>
            <span className="muted">
              <bdi>{formatSize(f.file.sizeBytes)}</bdi> · {formatDate(f.uploadedAt, i18n.language, { withYear: true })}
              {f.byAgent && ` · ${t('applications.byAgent')}`}
            </span>
            {f.canRemove && (
              <button
                type="button"
                className="link-btn"
                disabled={remove.isPending}
                aria-label={t('applications.papersList.removeNamed', { name, file: f.file.fileName })}
                onClick={() => onRemove(f)}
              >
                {t('common.delete')}
              </button>
            )}
          </small>
        ))}
        {files.length === 0 && onFile && <small className="muted">{t('applications.papersList.withEverest')}</small>}
        {error && (
          <small className="paper-error" role="alert">
            {error}
          </small>
        )}
      </div>
      {mayAdd && (
        <label className={`btn sm paper-pick ${required && !done ? 'primary' : ''}`} aria-disabled={pending}>
          {pending ? t('applications.papersList.uploading') : done ? t('applications.papersList.another') : t('documents.upload')}
          <input
            type="file"
            className="sr-only"
            accept={accept}
            aria-label={t('applications.papersList.uploadNamed', { name })}
            disabled={pending}
            onChange={(e) => {
              send(e.target.files?.[0])
              // The same file can be picked again after an error.
              e.target.value = ''
            }}
          />
        </label>
      )}
    </li>
  )
}

/**
 * The papers on a student's page: what their degree needs, then the rest. `zip`: where admissions downloads them
 * all at once, each named by the student's code, to submit them on a university's system.
 */
export function StudentPapersCard({ student, base, zip }: { student: RegisteredStudent; base: string; zip?: string }) {
  const { t } = useTranslation()
  const required = requiredPapers[student.applicant.degree ?? 'Bachelor']
  const missing = missingPapers([student.applicant.degree ?? 'Bachelor'], student.papersOnFile).length
  const more = student.papersOnFile.filter((k) => !required.includes(k) && !optionalPapers.includes(k))
  return (
    <section className="card" aria-labelledby="student-papers">
      <div className="pane-head">
        <h2 id="student-papers">{t('applications.papers')}</h2>
        <span className={`pill ${missing > 0 ? 'warn' : 'ok'}`}>
          {missing > 0 ? t('applications.papersList.missingCount', { count: missing }) : t('applications.papersList.complete')}
        </span>
        {zip && student.papersOnFile.length > 0 && (
          <a className="btn sm pane-end" href={zip} download title={t('applications.papersList.zipHint', { code: student.code })}>
            {t('applications.papersList.zip')}
          </a>
        )}
      </div>
      <PapersChecklist student={student} kinds={[...required, ...more]} base={base} required />
      <h3 className="papers-more">{t('applications.papersList.optional')}</h3>
      <PapersChecklist student={student} kinds={optionalPapers} base={base} />
    </section>
  )
}
