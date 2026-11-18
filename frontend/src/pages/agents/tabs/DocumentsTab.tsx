import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl, useAgentDocuments, useUploadAgentDocument } from '../../../agents/api'
import { documentTypes, type AgentDocumentType } from '../../../agents/types'
import Dialog from '../../../components/Dialog'
import QueryState from '../../../components/QueryState'
import { ApiError } from '../../../lib/api'
import { formatDate } from '../../../lib/format'

const MAX_BYTES = 10 * 1024 * 1024
const ACCEPT = 'application/pdf,image/jpeg,image/png,image/webp,image/heic'

function fileKind(contentType: string): string {
  if (contentType === 'application/pdf') return 'PDF'
  return contentType.replace('image/', '').toUpperCase().replace('JPEG', 'JPG')
}

export default function DocumentsTab({ agentId }: { agentId: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const documents = useAgentDocuments(agentId)
  const upload = useUploadAgentDocument(agentId)
  const [open, setOpen] = useState(false)
  const [type, setType] = useState<AgentDocumentType>('Other')
  const [title, setTitle] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)

  function start(preset?: AgentDocumentType) {
    setType(preset ?? 'Other')
    setTitle(preset ? t(`documents.types.${preset}`) : '')
    setFile(null)
    setError(null)
    setOpen(true)
  }

  function submit() {
    if (!file) return setError(t('documents.fileRequired'))
    if (file.size > MAX_BYTES) return setError(t('documents.tooBig'))
    const form = new FormData()
    form.append('type', type)
    form.append('title', title.trim() || t(`documents.types.${type}`))
    form.append('file', file)
    upload.mutate(form, {
      onSuccess: () => setOpen(false),
      onError: (err) =>
        setError(err instanceof ApiError && err.status === 400 ? t('documents.badFile') : t('common.saveError')),
    })
  }

  return (
    <>
      <div className="pane-head">
        <p>{t('documents.explainer')}</p>
        <button type="button" className="btn sm" onClick={() => start()}>
          {t('documents.upload')}
        </button>
      </div>

      <QueryState query={documents}>
        {(data) => (
          <div className="docs">
            {data.missingRequired.map((missing) => (
              <div key={missing} className="doc missing">
                <span className="ic" aria-hidden="true">
                  !
                </span>
                <div>
                  <b>{t(`documents.types.${missing}`)}</b>
                  <small>{t('documents.missing')}</small>
                </div>
                <button type="button" className="btn sm" onClick={() => start(missing)}>
                  {t('documents.uploadShort')}
                </button>
              </div>
            ))}
            {data.documents.map((doc) => (
              <div key={doc.id} className="doc">
                <span className="ic" aria-hidden="true">
                  {fileKind(doc.file.contentType)}
                </span>
                <div>
                  <b>{doc.title}</b>
                  <small>
                    {fileKind(doc.file.contentType)} · {t('documents.uploadedOn', { date: formatDate(doc.uploadedAt, lang, { withYear: true }) })}
                  </small>
                </div>
                <a className="btn sm" href={fileUrl(doc.file.id)} target="_blank" rel="noreferrer">
                  {t('documents.open')}
                </a>
              </div>
            ))}
            {data.documents.length === 0 && data.missingRequired.length === 0 && (
              <p className="empty">{t('documents.none')}</p>
            )}
          </div>
        )}
      </QueryState>

      <Dialog
        open={open}
        title={t('documents.uploadTitle')}
        submitLabel={t('documents.uploadShort')}
        submitting={upload.isPending}
        onClose={() => setOpen(false)}
        onSubmit={submit}
      >
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <label className="field">
          <span>{t('documents.type')}</span>
          <select
            value={type}
            onChange={(e) => {
              const next = e.target.value as AgentDocumentType
              if (!title || title === t(`documents.types.${type}`)) setTitle(t(`documents.types.${next}`))
              setType(next)
            }}
          >
            {documentTypes.map((d) => (
              <option key={d} value={d}>
                {t(`documents.types.${d}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('documents.title')}</span>
          <input maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('documents.file')}</span>
          <input type="file" accept={ACCEPT} required onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          <small className="muted">{t('documents.fileHint')}</small>
        </label>
      </Dialog>
    </>
  )
}
