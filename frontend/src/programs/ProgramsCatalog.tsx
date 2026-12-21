import { useEffect, useState, type ReactNode } from 'react'
import { useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../components/QueryState'
import { ApiError } from '../lib/api'
import { downloadPdf, usePrograms, useProgramFilterOptions } from './api'
import FilterChips from './FilterChips'
import ProgramFilterDialog from './ProgramFilterDialog'
import ProgramList from './ProgramList'
import { emptyFilter, type ProgramFilter, type ProgramRow } from './types'

/** Search, filters, the list and the PDF download. Shared by the agent portal and the staff page. */
export default function ProgramsCatalog({
  actions,
  rowActions,
  startWith,
  download: withDownload = true,
}: {
  actions?: ReactNode
  rowActions?: (row: ProgramRow) => ReactNode
  /** Filters already on when it opens; they can be taken off like any other. */
  startWith?: Partial<ProgramFilter>
  download?: boolean
}) {
  const { t, i18n } = useTranslation()
  // The quick search links here with ?search= or ?university=.
  const [params] = useSearchParams()
  const fromUrl = (): ProgramFilter => ({
    ...emptyFilter,
    ...startWith,
    search: params.get('search') ?? '',
    university: params.getAll('university'),
  })
  const [filter, setFilter] = useState<ProgramFilter>(fromUrl)
  const [search, setSearch] = useState(() => params.get('search') ?? '')
  const [page, setPage] = useState(1)
  // Picking another program or university in the quick search while already here only changes the
  // URL (the page stays mounted), so start over from the new link when it does.
  const urlKey = params.toString()
  const [seenUrl, setSeenUrl] = useState(urlKey)
  if (urlKey !== seenUrl) {
    setSeenUrl(urlKey)
    const next = fromUrl()
    setFilter(next)
    setSearch(next.search)
    setPage(1)
  }
  const [filtering, setFiltering] = useState(false)
  const [downloading, setDownloading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const programs = usePrograms(filter, page)
  const options = useProgramFilterOptions()

  // Search as you type, without a request per key.
  useEffect(() => {
    const timer = setTimeout(() => {
      setFilter((f) => (f.search === search ? f : { ...f, search }))
      setPage(1)
    }, 300)
    return () => clearTimeout(timer)
  }, [search])

  function change(next: ProgramFilter) {
    setFilter(next)
    setPage(1)
  }

  async function download() {
    setError(null)
    setDownloading(true)
    try {
      await downloadPdf(filter, i18n.language)
    } catch (err) {
      setError(err instanceof ApiError && err.code === 'too_many_rows' ? t('programs.tooMany') : t('programs.downloadError'))
    } finally {
      setDownloading(false)
    }
  }

  const active =
    filter.degree.length + filter.language.length + filter.university.length + filter.major.length + filter.country.length +
    filter.city.length + filter.status.length + (filter.priceFrom || filter.priceTo ? 1 : 0) +
    (filter.thesis !== 'any' ? 1 : 0) + (filter.distance !== 'any' ? 1 : 0) + (filter.evening !== 'any' ? 1 : 0)

  return (
    <section className="card">
      <div className="toolbar">
        <input
          type="search"
          className="search"
          placeholder={t('programs.search')}
          aria-label={t('programs.search')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <div className="actions">
          <button type="button" className="btn" onClick={() => setFiltering(true)}>
            {t('programs.filter.open')}
            {active > 0 && <span className="count-badge">{active}</span>}
          </button>
          {withDownload && (
            <button type="button" className="btn primary" disabled={downloading} onClick={() => void download()}>
              {downloading ? t('programs.downloading') : t('programs.download')}
            </button>
          )}
          {actions}
        </div>
      </div>
      <FilterChips filter={filter} options={options.data} onChange={change} />
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <QueryState query={programs}>
        {(data) =>
          data.items.length === 0 ? (
            <p className="empty">{t('programs.none')}</p>
          ) : (
            <>
              <p className="muted" role="status" style={{ margin: '0 0 8px' }}>
                {t('programs.count', { count: data.total })}
              </p>
              <ProgramList rows={data.items} actions={rowActions} />
              {data.total > data.pageSize && (
                <nav className="pager" aria-label={t('programs.pages')}>
                  <button type="button" className="btn sm" disabled={page <= 1} onClick={() => setPage(page - 1)}>
                    {t('programs.previous')}
                  </button>
                  <span>
                    {t('programs.range', {
                      from: (data.page - 1) * data.pageSize + 1,
                      to: Math.min(data.page * data.pageSize, data.total),
                      total: data.total,
                    })}
                  </span>
                  <button type="button" className="btn sm" disabled={page * data.pageSize >= data.total} onClick={() => setPage(page + 1)}>
                    {t('programs.next')}
                  </button>
                </nav>
              )}
            </>
          )
        }
      </QueryState>

      <ProgramFilterDialog
        open={filtering}
        value={filter}
        options={options.data}
        onClose={() => setFiltering(false)}
        onApply={(next) => {
          setFiltering(false)
          change(next)
        }}
      />
    </section>
  )
}
