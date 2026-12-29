import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { documentPath, useLinkedDocuments } from '../../documents/api'
import { formatDate } from '../../lib/format'

/** Documents linked to this student: a receipt that covers many students shows on each of them (R10-01). */
export default function StudentDocumentsCard({ studentId }: { studentId: string }) {
  const { t, i18n } = useTranslation()
  const query = useLinkedDocuments(studentId)

  return (
    <section className="card" aria-labelledby="student-documents">
      <h2 id="student-documents">{t('library.linked.title')}</h2>
      <QueryState query={query}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="empty">{t('library.linked.none')}</p>
          ) : (
            <ul>
              {rows.map((d) => (
                <li key={d.id}>
                  <Link to={documentPath(d.source, d.id)}>{d.title}</Link>{' '}
                  <span className="muted">
                    · {t(`library.categories.${d.category}`)}
                    {d.startsOn && ` · ${formatDate(d.startsOn, i18n.language, { withYear: true })}`}
                  </span>
                </li>
              ))}
            </ul>
          )
        }
      </QueryState>
    </section>
  )
}
