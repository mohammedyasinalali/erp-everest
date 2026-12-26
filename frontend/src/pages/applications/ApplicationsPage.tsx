import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useApplications } from '../../applications/api'
import { stages, type ApplicationStage } from '../../applications/types'
import { ApplicationsTable } from '../../applications/ui'
import ExportButton from '../../components/ExportButton'
import QueryState from '../../components/QueryState'

type View = ApplicationStage | 'open'
const views: View[] = ['open', ...stages]

/** The admissions queue: open applications, longest-waiting first (R01-05), or one stage. */
export default function ApplicationsPage() {
  const { t } = useTranslation()
  const [view, setView] = useState<View>('open')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const list = useApplications(view, search, page)
  const counts = list.data?.counts ?? {}

  function count(v: View): number | undefined {
    if (!list.data) return undefined
    if (v === 'open')
      return (['Submitted', 'MissingPapers', 'PreliminaryAcceptance', 'PaymentUnderReview'] as const).reduce(
        (sum, s) => sum + (counts[s] ?? 0),
        0,
      )
    return counts[v] ?? 0
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('applications.title')}</h1>
          <p>{t('applications.subtitle')}</p>
        </div>
        <div className="actions">
          <ExportButton table="applications" params={{ stage: view === 'open' ? undefined : view, search }} />
        </div>
      </div>
      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('applications.search')}
            aria-label={t('applications.search')}
            value={search}
            onChange={(e) => (setSearch(e.target.value), setPage(1))}
          />
          <div className="filters" role="group" aria-label={t('applications.cols.stage')}>
            {views.map((v) => (
              <button key={v} type="button" aria-pressed={view === v} onClick={() => (setView(v), setPage(1))}>
                {v === 'open' ? t('applications.open') : t(`applications.stages.${v}`)}
                {count(v) !== undefined && <span className="count"> {count(v)}</span>}
              </button>
            ))}
          </div>
        </div>
        <QueryState query={list}>
          {(data) =>
            data.items.length === 0 ? (
              <p className="empty">{t('applications.none')}</p>
            ) : (
              <>
                <ApplicationsTable rows={data.items} linkTo={(a) => `/applications/${a.id}`} />
                {(page > 1 || data.hasMore) && (
                  <div className="pager">
                    <button type="button" className="btn sm" disabled={page === 1} onClick={() => setPage(page - 1)}>
                      {t('programs.previous')}
                    </button>
                    <button type="button" className="btn sm" disabled={!data.hasMore} onClick={() => setPage(page + 1)}>
                      {t('programs.next')}
                    </button>
                  </div>
                )}
              </>
            )
          }
        </QueryState>
      </section>
    </>
  )
}
