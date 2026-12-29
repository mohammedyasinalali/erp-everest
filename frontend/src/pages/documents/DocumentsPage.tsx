import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import Icon, { type IconName } from '../../components/Icon'
import QueryState from '../../components/QueryState'
import { documentPath, useDocuments } from '../../documents/api'
import { dateRange, statePill, stateText } from '../../documents/text'
import { categories, states, type DocumentCategory, type DocumentFilters, type DocumentItem } from '../../documents/types'
import DocumentFormDialog from './DocumentFormDialog'
import styles from './DocumentsPage.module.css'

const icons: Record<DocumentCategory, IconName> = {
  Agent: 'briefcase',
  Employee: 'users',
  University: 'file',
  Company: 'file',
  Handover: 'receipt',
  CompanyInfo: 'folder',
  Receipt: 'receipt',
}

const noFilters: DocumentFilters = { category: '', state: '', search: '', archived: false, page: 1 }

/** All company documents, following design/mockups/documents.html. */
export default function DocumentsPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { state } = useAuth()
  const isAdmin = state.user?.role === 'Admin'
  const isHr = state.user?.isHr ?? false
  const [filters, setFilters] = useState(noFilters)
  const [uploading, setUploading] = useState(false)
  const documents = useDocuments(filters)

  // Fewer documents than before (one archived, say) can leave this page past the end: go to the last one.
  if (documents.data && !documents.isPlaceholderData) {
    const lastPage = Math.max(1, Math.ceil(documents.data.total / documents.data.pageSize))
    if (filters.page > lastPage) setFilters((f) => ({ ...f, page: lastPage }))
  }

  // Any change of filter starts again from the first page.
  const filter = (change: Partial<DocumentFilters>) => setFilters((f) => ({ ...f, page: 1, ...change }))
  const shown = categories.filter((c) => c !== 'Employee' || isHr)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('library.title')}</h1>
          <p>{t('library.subtitle')}</p>
        </div>
        {/* An account kept for a handover reads the documents and adds none. */}
        {!state.user?.handoverUntil && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setUploading(true)}>
              + {t('library.upload')}
            </button>
          </div>
        )}
      </div>

      <section className={`card ${styles.filters}`}>
        <div className="toolbar">
          <input
            type="search"
            className="search"
            maxLength={200}
            placeholder={t('library.search')}
            aria-label={t('library.search')}
            value={filters.search}
            onChange={(e) => filter({ search: e.target.value })}
          />
          <select
            className={styles.select}
            aria-label={t('library.stateLabel')}
            value={filters.state}
            onChange={(e) => filter({ state: e.target.value as DocumentFilters['state'] })}
          >
            <option value="">{t('library.allStates')}</option>
            {states.map((s) => (
              <option key={s} value={s}>
                {t(`library.states.${s}`)}
              </option>
            ))}
          </select>
          {isAdmin && (
            <label className={styles.archived}>
              <input type="checkbox" checked={filters.archived} onChange={(e) => filter({ archived: e.target.checked })} />
              {t('library.archived')}
            </label>
          )}
        </div>
        <div className="filters" role="group" aria-label={t('library.typeLabel')}>
          <button type="button" aria-pressed={filters.category === ''} onClick={() => filter({ category: '' })}>
            {t('library.all')}
          </button>
          {shown.map((c) => (
            <button key={c} type="button" aria-pressed={filters.category === c} onClick={() => filter({ category: c })}>
              {t(`library.categories.${c}`)}
            </button>
          ))}
        </div>
      </section>

      <QueryState query={documents}>
        {(page) => {
          const pages = Math.max(1, Math.ceil(page.total / page.pageSize))
          return (
            <>
              <p className={styles.count} role="status">
                {t('library.count', { count: page.total })}
              </p>
              {page.items.length === 0 ? (
                <section className="card">
                  <p className="empty">
                    {t('library.none')}{' '}
                    <button type="button" className="link-btn" onClick={() => setFilters(noFilters)}>
                      {t('library.clear')}
                    </button>
                  </p>
                </section>
              ) : (
                <div className={styles.grid}>
                  {page.items.map((item) => (
                    <DocumentCard key={`${item.source}-${item.id}`} item={item} />
                  ))}
                </div>
              )}
              {pages > 1 && (
                <nav className="pager" aria-label={t('library.pages')}>
                  <button
                    type="button"
                    className="btn sm"
                    disabled={filters.page <= 1}
                    onClick={() => setFilters((f) => ({ ...f, page: f.page - 1 }))}
                  >
                    {t('library.previous')}
                  </button>
                  <span>{t('library.pageOf', { page: filters.page, pages })}</span>
                  <button
                    type="button"
                    className="btn sm"
                    disabled={filters.page >= pages}
                    onClick={() => setFilters((f) => ({ ...f, page: f.page + 1 }))}
                  >
                    {t('library.next')}
                  </button>
                </nav>
              )}
            </>
          )
        }}
      </QueryState>

      <DocumentFormDialog
        open={uploading}
        mode="create"
        category={filters.category || 'Agent'}
        onClose={() => setUploading(false)}
        onSaved={(saved) => {
          setUploading(false)
          void navigate(documentPath(saved.item.source, saved.item.id))
        }}
      />
    </>
  )
}

function DocumentCard({ item }: { item: DocumentItem }) {
  const { t, i18n } = useTranslation()
  const dates = dateRange(t, i18n.language, item.startsOn, item.endsOn)
  return (
    <Link to={documentPath(item.source, item.id)} className={styles.card}>
      <span className={styles.kind}>
        <span className={styles.ic}>
          <Icon name={icons[item.category]} />
        </span>
        {t(`library.categories.${item.category}`)}
      </span>
      <h2>{item.title}</h2>
      {item.party && <span className={styles.party}>{item.party}</span>}
      {dates && <span className={styles.dates}>{dates}</span>}
      <span className={statePill(item.state)}>{stateText(t, item)}</span>
    </Link>
  )
}
