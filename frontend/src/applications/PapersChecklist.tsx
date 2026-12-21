import { useState, type DragEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../agents/api'
import { ApiError } from '../lib/api'
import { ACCEPTED_FILE_TYPES, formatSize, isAcceptedFile, MAX_FILE_BYTES } from '../lib/files'
import { formatDate } from '../lib/format'
import { useRemoveStudentFile, useUploadStudentFile } from './api'
import { missingPapers, optionalPapers, requiredPapers } from './papers'
import type { RegisteredStudent, StudentFile, StudentFileKind } from './types'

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
          canRemove={student.applications.length === 0}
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
  canRemove,
}: {
  kind: StudentFileKind
  files: StudentFile[]
  onFile: boolean
  base: string
  required: boolean
  canRemove: boolean
}) {
  const { t, i18n } = useTranslation()
  const upload = useUploadStudentFile(base)
  const remove = useRemoveStudentFile(base)
  const [error, setError] = useState<string | null>(null)
  const [over, setOver] = useState(false)
  const name = t(`applications.paperKinds.${kind}`)
  const done = files.length > 0 || onFile

  function send(file: File | undefined) {
    if (!file || upload.isPending) return
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file)) return setError(t('upload.errors.type'))
    setError(null)
    upload.mutate(
      { kind, file },
      {
        onError: (err) => setError(err instanceof ApiError && err.status === 400 ? t('upload.errors.invalid') : t('upload.errors.network')),
      },
    )
  }

  function onDrop(e: DragEvent) {
    e.preventDefault()
    setOver(false)
    send(e.dataTransfer.files?.[0])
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
        setOver(true)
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
            {canRemove && (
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
      <label className={`btn sm paper-pick ${required && !done ? 'primary' : ''}`} aria-disabled={upload.isPending}>
        {upload.isPending ? t('applications.papersList.uploading') : done ? t('applications.papersList.another') : t('documents.upload')}
        <input
          type="file"
          className="sr-only"
          accept={ACCEPTED_FILE_TYPES}
          aria-label={t('applications.papersList.uploadNamed', { name })}
          disabled={upload.isPending}
          onChange={(e) => {
            send(e.target.files?.[0])
            // The same file can be picked again after an error.
            e.target.value = ''
          }}
        />
      </label>
    </li>
  )
}

/** The papers on a student's page: what their degree needs, then the rest. */
export function StudentPapersCard({ student, base }: { student: RegisteredStudent; base: string }) {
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
      </div>
      <PapersChecklist student={student} kinds={[...required, ...more]} base={base} required />
      <h3 className="papers-more">{t('applications.papersList.optional')}</h3>
      <PapersChecklist student={student} kinds={optionalPapers} base={base} />
    </section>
  )
}
