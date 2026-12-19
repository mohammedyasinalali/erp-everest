import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { documentTypes, type AgentDocumentType } from '../../agents/types'
import { useAuth } from '../../auth/context'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import { isGoneError, useEditDocument, useParties, useUploadDocument, useUploadVersion } from '../../documents/api'
import { categories, type DocumentCategory, type DocumentDetails } from '../../documents/types'
import { ApiError } from '../../lib/api'
import { isAcceptedFile, MAX_FILE_BYTES } from '../../lib/files'
import { formatDate } from '../../lib/format'
import styles from './DocumentsPage.module.css'
import GoneNotice from './GoneNotice'

type Mode = 'create' | 'renew' | 'edit'

interface Form {
  category: DocumentCategory
  agentType: AgentDocumentType
  title: string
  partyId: string
  partyName: string
  startsOn: string
  endsOn: string
  open: boolean
  /** A cloud link in place of an uploaded file. */
  byLink: boolean
  url: string
  secret: boolean
}

function initialForm(mode: Mode, category: DocumentCategory, details?: DocumentDetails): Form {
  const editing = mode === 'edit' ? details?.item : undefined
  return {
    category: details?.item.category ?? category,
    agentType: details?.agentDocumentType ?? 'AgencyContract',
    title: details?.item.title ?? '',
    partyId: details?.partyId ?? '',
    partyName: '',
    startsOn: editing?.startsOn ?? '',
    endsOn: editing?.endsOn ?? '',
    open: editing ? editing.endsOn === null : false,
    byLink: false,
    url: '',
    secret: false,
  }
}

/** Upload a document, add a new version of one, or correct its title and dates. */
export default function DocumentFormDialog({
  open,
  mode,
  category = 'Agent',
  details,
  onClose,
  onSaved,
}: {
  open: boolean
  mode: Mode
  category?: DocumentCategory
  details?: DocumentDetails
  onClose: () => void
  onSaved: (saved: DocumentDetails) => void
}) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const upload = useUploadDocument()
  const addVersion = useUploadVersion(details?.item.id ?? '')
  const edit = useEditDocument(details?.item.id ?? '')
  const [form, setForm] = useState(() => initialForm(mode, category, details))
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)
  // The document was archived by someone else meanwhile: nothing more can be done with it here.
  const [gone, setGone] = useState(false)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm(initialForm(mode, category, details))
      setFile(null)
      setError(null)
      setGone(false)
    }
  }

  const creating = mode === 'create'
  const isPaper = creating ? form.category === 'Agent' : details?.item.source === 'agent'
  // An agent's renewed paper is a paper of its own, with its own title.
  const hasTitle = mode !== 'renew' || isPaper
  const hasDates = !isPaper || form.agentType === 'AgencyContract'
  const linked = form.category === 'Agent' || form.category === 'Employee' || form.category === 'University'
  const hasParty = creating && form.category !== 'CompanyInfo' && form.category !== 'Receipt'
  // An agent's paper is always an uploaded file; the rest can be kept elsewhere and linked.
  const byLink = form.byLink && !isPaper && mode !== 'edit'
  const isCeo = state.user?.position === 'Ceo'
  const parties = useParties(form.category, open && creating && linked)
  const allowed = categories.filter((c) => c !== 'Employee' || (state.user?.isHr ?? false))
  // The name writes itself from the type, the party and the date (R10-01) until someone types one.
  const partyText = linked ? ((parties.data ?? []).find((p) => p.id === form.partyId)?.name ?? '') : form.partyName.trim()
  const autoTitle = [
    isPaper ? t(`documents.types.${form.agentType}`) : t(`library.categories.${form.category}`),
    hasParty ? partyText : '',
    // Written out ("19 December 2026"): bare digits and dashes get reordered inside Arabic text.
    form.startsOn ? formatDate(form.startsOn, i18n.language, { withYear: true }) : '',
  ]
    .filter(Boolean)
    .join(' · ')
  const title = form.title.trim() || (creating ? autoTitle : '')
  const set = (change: Partial<Form>) => {
    setForm((f) => ({ ...f, ...change }))
    setError(null)
  }

  function problem(): string | null {
    if (hasTitle && !title) return t('library.errors.title')
    if (hasParty && !(linked ? form.partyId : form.partyName.trim())) return t('library.errors.party')
    if (hasDates) {
      if (!form.startsOn) return t('library.errors.startsOn')
      if (!form.open && !form.endsOn) return t('library.errors.endsOn')
      if (!form.open && form.endsOn < form.startsOn) return t('library.errors.order')
    }
    if (mode === 'edit') return null
    if (byLink) return /^https:\/\/\S+$/.test(form.url.trim()) ? null : t('library.errors.url')
    if (!file) return t('library.errors.file')
    if (file.size > MAX_FILE_BYTES) return t('library.errors.tooBig')
    return isAcceptedFile(file) ? null : t('library.errors.type')
  }

  function errorText(err: unknown): string {
    if (err instanceof ApiError && err.status === 409) {
      if (err.code === 'version_exists') return t('library.errors.versionExists')
      return err.code === 'document_archived' ? t('library.errors.archived') : t('library.errors.changed')
    }
    if (err instanceof ApiError && err.errors.file) return t('library.errors.content')
    if (err instanceof ApiError && err.errors.url) return t('library.errors.url')
    if (err instanceof ApiError && err.status === 400) return t('library.errors.invalid')
    return t('common.saveError')
  }

  function submit() {
    const message = problem()
    setError(message)
    if (message) return

    const callbacks = {
      onSuccess: onSaved,
      // Renewing or editing one that was archived meanwhile gets its own message and a way back.
      onError: (err: unknown) => (!creating && isGoneError(err) ? setGone(true) : setError(errorText(err))),
    }
    const endsOn = form.open ? null : form.endsOn
    if (mode === 'edit') {
      edit.mutate({ fileId: details!.file?.id ?? null, title, startsOn: form.startsOn, endsOn }, callbacks)
      return
    }

    const data = new FormData()
    if (creating || isPaper) {
      data.append('category', isPaper ? 'Agent' : form.category)
      if (isPaper) data.append('agentDocumentType', form.agentType)
      data.append('title', title)
      if (form.secret && isCeo && !isPaper) data.append('secret', 'true')
      if (linked || isPaper) data.append('partyId', form.partyId)
      else if (hasParty) data.append('partyName', form.partyName.trim())
    }
    if (hasDates) {
      data.append('startsOn', form.startsOn)
      if (endsOn) data.append('endsOn', endsOn)
    }
    if (byLink) data.append('url', form.url.trim())
    else data.append('file', file!)
    ;(creating || isPaper ? upload : addVersion).mutate(data, callbacks)
  }

  return (
    <Dialog
      open={open}
      title={t(`library.form.${mode}`)}
      submitLabel={mode === 'edit' ? t('common.save') : t('library.form.submit')}
      submitting={upload.isPending || addVersion.isPending || edit.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {gone ? (
        <GoneNotice />
      ) : (
        error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )
      )}
      {creating && (
        <label className="field">
          <span>{t('library.type')}</span>
          <select
            value={form.category}
            onChange={(e) => set({ category: e.target.value as DocumentCategory, partyId: '', partyName: '' })}
          >
            {allowed.map((c) => (
              <option key={c} value={c}>
                {t(`library.categories.${c}`)}
              </option>
            ))}
          </select>
        </label>
      )}
      {creating && isPaper && (
        <label className="field">
          <span>{t('library.form.paperType')}</span>
          <select value={form.agentType} onChange={(e) => set({ agentType: e.target.value as AgentDocumentType })}>
            {documentTypes.map((d) => (
              <option key={d} value={d}>
                {t(`documents.types.${d}`)}
              </option>
            ))}
          </select>
        </label>
      )}
      {hasTitle && (
        <label className="field">
          <span>{t('library.form.title')}</span>
          <input
            maxLength={200}
            value={form.title}
            placeholder={creating ? autoTitle : undefined}
            onChange={(e) => set({ title: e.target.value })}
          />
        </label>
      )}
      {hasParty && (
        <label className="field">
          <span>{t('library.party')}</span>
          {linked ? (
            <select value={form.partyId} onChange={(e) => set({ partyId: e.target.value })}>
              <option value="">{t('library.form.choose')}</option>
              {(parties.data ?? []).map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          ) : (
            <input maxLength={200} value={form.partyName} onChange={(e) => set({ partyName: e.target.value })} />
          )}
        </label>
      )}
      {hasDates && (
        <>
          <div className="field-row">
            <label className="field">
              <span>{t('library.startsOn')}</span>
              <input type="date" value={form.startsOn} onChange={(e) => set({ startsOn: e.target.value })} />
            </label>
            <label className="field">
              <span>{t('library.endsOn')}</span>
              <input
                type="date"
                value={form.open ? '' : form.endsOn}
                disabled={form.open}
                onChange={(e) => set({ endsOn: e.target.value })}
              />
            </label>
          </div>
          <label className={styles.check}>
            <input type="checkbox" checked={form.open} onChange={(e) => set({ open: e.target.checked })} />
            {t('library.form.noEnd')}
          </label>
        </>
      )}
      {mode !== 'edit' && !isPaper && (
        <label className={styles.check}>
          <input type="checkbox" checked={form.byLink} onChange={(e) => set({ byLink: e.target.checked })} />
          {t('library.form.byLink')}
        </label>
      )}
      {byLink && (
        <label className="field">
          <span>{t('library.form.url')}</span>
          <input
            inputMode="url"
            dir="ltr"
            maxLength={1000}
            placeholder="https://"
            value={form.url}
            onChange={(e) => set({ url: e.target.value })}
          />
        </label>
      )}
      {mode !== 'edit' && !byLink && (
        <FileDrop
          camera
          file={file}
          onChange={(next) => {
            setFile(next)
            setError(null)
          }}
        />
      )}
      {creating && isCeo && !isPaper && (
        <label className={styles.check}>
          <input type="checkbox" checked={form.secret} onChange={(e) => set({ secret: e.target.checked })} />
          {t('library.form.secret')}
        </label>
      )}
    </Dialog>
  )
}
