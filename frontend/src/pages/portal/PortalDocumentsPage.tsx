import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../../agents/api'
import type { AgentDocumentType } from '../../agents/types'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { fileKind } from '../../lib/files'
import { formatDate } from '../../lib/format'
import { fileProblem, uploadRefused } from '../../lib/uploads'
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
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function start(preset?: AgentDocumentType) {
    const initial = preset && uploadable.includes(preset) ? preset : 'Other'
    setType(initial)
    setTitle(initial === 'Other' ? '' : t(`documents.types.${initial}`))
    setFile(null)
    setProblem(null)
    setOpen(true)
  }

  function submit() {
    if (!file) return
    const form = new FormData()
    form.append('type', type)
    form.append('title', title.trim() || t(`documents.types.${type}`))
    form.append('file', file)
    upload.mutate(form, {
      onSuccess: () => setOpen(false),
      onError: (err) => setProblem(uploadRefused(err, t)),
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
        check={() => ({ file: fileProblem(file, t) })}
        problem={problem}
        onClose={() => setOpen(false)}
        onSubmit={submit}
      >
        <label className="field">
          <span>{t('documents.type')}</span>
          <select
            name="type"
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
          <input name="title" maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
        <FileDrop file={file} onChange={setFile} />
      </Dialog>
    </>
  )
}
