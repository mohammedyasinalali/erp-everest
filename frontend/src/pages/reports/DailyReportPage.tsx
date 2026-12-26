import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate } from '../../lib/format'
import { useDailyReport } from '../../reports/api'
import NotFoundPage from '../NotFoundPage'
import ManagementView from './ManagementView'

/** One day's report: the figures as they were when it was made, not as they are now. */
export default function DailyReportPage() {
  const { date = '' } = useParams()
  const { t, i18n } = useTranslation()
  const query = useDailyReport(date)
  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/reports">{t('reports.daily.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{/^\d{4}-\d{2}-\d{2}$/.test(date) ? formatDate(date, i18n.language, { withYear: true }) : date}</span>
      </nav>
      <QueryState query={query}>
        {(view) => (
          <>
            <div className="page-head">
              <div>
                <h1>{t('reports.daily.of', { date: formatDate(view.report.date, i18n.language, { withYear: true }) })}</h1>
                <p>{t('reports.daily.frozen')}</p>
              </div>
            </div>
            <ManagementView summary={view.content} filter={null} />
          </>
        )}
      </QueryState>
    </>
  )
}
