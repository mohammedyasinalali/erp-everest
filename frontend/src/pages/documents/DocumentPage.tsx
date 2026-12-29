import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../../agents/api'
import { useAuth } from '../../auth/context'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { documentPath, useDocument, useRestoreDocument } from '../../documents/api'
import { dateRange, stateText } from '../../documents/text'
import type { DocumentDetails, DocumentSource } from '../../documents/types'
import { ApiError } from '../../lib/api'
import { formatSize } from '../../lib/files'
import { formatDate } from '../../lib/format'
import ArchiveDialog from './ArchiveDialog'
import { LinksCard, SecretCard } from './DocumentExtras'
import DocumentFormDialog from './DocumentFormDialog'
import styles from './DocumentsPage.module.css'

/** One document: its dates, file and older versions. */
export default function DocumentPage({ source = 'document' }: { source?: DocumentSource }) {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const document = useDocument(source, id)

  if (document.error instanceof ApiError && document.error.status === 404) {
    return (
      <p className="empty">
        {t('library.notFound')} <Link to="/documents">{t('library.title')}</Link>
      </p>
    )
  }
  return <QueryState query={document}>{(details) => <Details key={id} details={details} />}</QueryState>
}

function Details({ details }: { details: DocumentDetails }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const isAdmin = state.user?.role === 'Admin'
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'renew' | 'edit' | 'archive' | null>(null)
  const restore = useRestoreDocument(details.item.id)
  const { item } = details
  const isPaper = item.source === 'agent'
  // Receipts and "other" papers stand alone; a new one isn't a new version of the old one.
  const standsAlone = details.agentDocumentType === 'PayoutReceipt' || details.agentDocumentType === 'Other'
  const show = (iso: string) => formatDate(iso, lang, { withYear: true })
  const close = () => setDialog(null)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/documents">{t('library.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{item.title}</span>
      </nav>

      <div className="page-head">
        <div>
          <h1>
            {item.title}{' '}
            {details.secret && <span className="pill rejected">{t('library.secret.badge')}</span>}
          </h1>
          <p>
            {details.code && <bdi>{details.code}</bdi>}
            {details.code && item.party && ' · '}
            {item.party}
          </p>
        </div>
        <div className="actions">
          {details.file ? (
            <a className="btn" href={fileUrl(details.file.id, true)}>
              {t('library.download')}
            </a>
          ) : (
            details.url && (
              <a className="btn" href={details.url} target="_blank" rel="noreferrer noopener">
                {t('library.openLink')}
              </a>
            )
          )}
          {details.archived
            ? isAdmin && (
                <button type="button" className="btn primary" disabled={restore.isPending} onClick={() => restore.mutate(undefined)}>
                  {t('library.restore')}
                </button>
              )
            : !isPaper && (
                <>
                  {details.canEdit && (
                    <button type="button" className="btn" onClick={() => setDialog('edit')}>
                      {t('common.edit')}
                    </button>
                  )}
                  {details.canArchive && (
                    <button type="button" className="btn" onClick={() => setDialog('archive')}>
                      {t('library.archive.submit')}
                    </button>
                  )}
                </>
              )}
          {!details.archived && !standsAlone && details.canEdit && (
            <button type="button" className="btn primary" onClick={() => setDialog('renew')}>
              {t('library.renew')}
            </button>
          )}
        </div>
      </div>

      {details.archived && (
        <p className="notice" role="status">
          {t('library.archivedNote', { reason: details.archiveReason })}
        </p>
      )}
      {restore.isError && (
        <p className="notice" role="alert">
          {t('common.saveError')}
        </p>
      )}

      <div className="boxes three">
        <StatBox label={t('library.startsOn')} value={item.startsOn ? show(item.startsOn) : '—'} />
        <StatBox label={t('library.endsOn')} value={item.endsOn ? show(item.endsOn) : '—'} />
        <StatBox
          label={t('library.state')}
          value={stateText(t, item)}
          alert={item.state === 'EndingSoon' || item.state === 'Ended'}
        />
      </div>

      <section className="card">
        <h2>{t('library.details')}</h2>
        <dl className={styles.facts}>
          <dt>{t('library.type')}</dt>
          <dd>{details.agentDocumentType ? t(`documents.types.${details.agentDocumentType}`) : t(`library.categories.${item.category}`)}</dd>
          <dt>{t('library.file')}</dt>
          <dd>
            {details.file ? (
              <>
                <a href={fileUrl(details.file.id)} target="_blank" rel="noreferrer">
                  <bdi>{details.file.fileName}</bdi>
                </a>{' '}
                · <bdi>{formatSize(details.file.sizeBytes)}</bdi>
              </>
            ) : (
              <a href={details.url ?? '#'} target="_blank" rel="noreferrer noopener">
                {t('library.cloudLink')}
              </a>
            )}
          </dd>
          <dt>{t('library.uploadedBy')}</dt>
          <dd>{details.uploadedBy ?? t('library.unknown')}</dd>
          <dt>{t('library.uploadedOn')}</dt>
          <dd>{show(details.uploadedAt)}</dd>
        </dl>
      </section>

      <section className="card">
        <h2>{t('library.oldVersions')}</h2>
        {details.oldVersions.length === 0 ? (
          <p className="empty">{t('library.noOldVersions')}</p>
        ) : (
          <ul className={styles.versions}>
            {details.oldVersions.map((v) => (
              <li key={v.file?.id ?? v.uploadedAt}>
                <div>
                  <bdi>{v.file?.fileName ?? t('library.cloudLink')}</bdi>
                  <small>{dateRange(t, lang, v.startsOn, v.endsOn) || t('library.uploadedAt', { date: show(v.uploadedAt) })}</small>
                </div>
                <a className="btn sm" href={v.file ? fileUrl(v.file.id) : (v.url ?? '#')} target="_blank" rel="noreferrer noopener">
                  {t('documents.open')}
                </a>
              </li>
            ))}
          </ul>
        )}
      </section>

      {!isPaper && <LinksCard details={details} />}
      {!isPaper && details.canManageSecret && !details.archived && <SecretCard details={details} />}

      <DocumentFormDialog
        open={dialog === 'renew' || dialog === 'edit'}
        mode={dialog === 'edit' ? 'edit' : 'renew'}
        details={details}
        onClose={close}
        onSaved={(saved) => {
          close()
          // A renewed agent paper has a new id.
          if (saved.item.id !== item.id) void navigate(documentPath(saved.item.source, saved.item.id), { replace: true })
        }}
      />
      <ArchiveDialog open={dialog === 'archive'} id={item.id} onClose={close} />
    </>
  )
}
