import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../../agents/api'
import type { AgentDocumentType } from '../../agents/types'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { fileKind, isAcceptedFile, MAX_FILE_BYTES } from '../../lib/files'
import { formatDate } from '../../lib/format'
import { usePortalDocuments, useUploadPortalDocument } from '../../portal/api'
import PortalPageHead from './PortalPageHead'

/** What an agent may upload; contracts and payout receipts come from the company. */
const uploadable: AgentDocumentType[] = ['BankDetails', 'IdentityDocument', 'CommercialRegistration', 'Other']

export default function PortalDocumentsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const documents = usePortalDocuments()
  const upload = useUploadPortalDocument()
  const [open, setOpen] = useState(false)
  const [type, setType] = useState<AgentDocumentType>('Other')
  const [title, setTitle] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)

  function start(preset?: AgentDocumentType) {
    const initial = preset && uploadable.includes(preset) ? preset : 'Other'
    setType(initial)
    setTitle(initial === 'Other' ? '' : t(`documents.types.${initial}`))
    setFile(null)
    setError(null)
    setOpen(true)
  }

  function submit() {
    if (!file) return setError(t('upload.errors.noFile'))
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file)) return setError(t('upload.errors.type'))
    const form = new FormData()
    form.append('type', type)
    form.append('title', title.trim() || t(`documents.types.${type}`))
    form.append('file', file)
    upload.mutate(form, {
      onSuccess: () => setOpen(false),
      onError: (err) =>
        setError(err instanceof ApiError && err.status === 400 ? t('upload.errors.invalid') : t('upload.errors.network')),
    })
  }

  return (
    <>
      <PortalPageHead title={t('portal.nav.documents')} subtitle={t('portal.documents.subtitle')} />
      <section className="card">
        <div className="pane-head">
          <p>{t('portal.documents.explainer')}</p>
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
                    <small>
                      {missing === 'BankDetails' ? t('portal.documents.bankNeeded') : t('documents.missing')}
                    </small>
                  </div>
                  {uploadable.includes(missing) ? (
                    <button type="button" className="btn sm primary" onClick={() => start(missing)}>
                      {t('documents.uploadShort')}
                    </button>
                  ) : (
                    <small className="muted" style={{ marginInlineStart: 'auto' }}>
                      {t('portal.documents.fromCompany')}
                    </small>
                  )}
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
                      {fileKind(doc.file.contentType)} · {formatDate(doc.uploadedAt, lang, { withYear: true })}
                    </small>
                  </div>
                  <a className="btn sm" href={fileUrl(doc.file.id, true)}>
                    {t('portal.documents.download')}
                  </a>
                </div>
              ))}
              {data.documents.length === 0 && data.missingRequired.length === 0 && (
                <p className="empty">{t('documents.none')}</p>
              )}
            </div>
          )}
        </QueryState>
      </section>

      <Dialog
        open={open}
        title={t('documents.upload')}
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
              if (!title || title === t(`documents.types.${type}`)) setTitle(next === 'Other' ? '' : t(`documents.types.${next}`))
              setType(next)
            }}
          >
            {uploadable.map((d) => (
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
        <FileDrop
          file={file}
          onChange={(next) => {
            setFile(next)
            setError(null)
          }}
        />
      </Dialog>
    </>
  )
}
