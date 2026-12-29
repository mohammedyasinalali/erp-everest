import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can, mayOpenStudentFile } from '../../auth/types'
import ContactButtons from '../../components/ContactButtons'
import ExportButton from '../../components/ExportButton'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { formatDate } from '../../lib/format'
import { useStudents, useStudentsSummary } from '../../students/api'
import type { StudentListFilter, StudentListItem } from '../../students/types'

const filters: StudentListFilter[] = ['All', 'MissingPapers', 'MissingReceipts', 'PendingReview', 'Direct']

export default function StudentsPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { user } = useAuth().state
  const mayAdd = mayOpenStudentFile(user)
  // Receipts wait for whoever records payments.
  const mayReview = can(user, 'enrollments.manage')
  const [filter, setFilter] = useState<StudentListFilter>('All')
  const [search, setSearch] = useState('')
  const summary = useStudentsSummary()
  const students = useStudents(filter, search)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('students.title')}</h1>
          <p>{t('students.subtitle')}</p>
        </div>
        <div className="actions">
          <ExportButton table="students" params={{ filter, search }} />
          {mayAdd && (
            <Link to="/students/new" className="btn primary">
              + {t('students.add')}
            </Link>
          )}
        </div>
      </div>

      {summary.data && (
        <div className="boxes">
          <StatBox
            label={t('students.stats.total')}
            value={summary.data.total}
            note={<span className="pill muted">{t('students.stats.direct', { count: summary.data.direct })}</span>}
          />
          <StatBox
            label={t('students.stats.missing')}
            value={summary.data.withMissingReceipts}
            alert={summary.data.withMissingReceipts > 0}
            note={<span className="pill warn">{t('students.stats.missingNote')}</span>}
          />
          {mayReview && (
            <StatBox
              label={t('students.stats.toReview')}
              value={summary.data.receiptsToReview}
              note={<span className="pill info">{t('students.stats.toReviewNote')}</span>}
            />
          )}
        </div>
      )}

      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('students.search')}
            aria-label={t('students.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="filters" role="group" aria-label={t('students.filterLabel')}>
            {filters.map((f) => (
              <button key={f} type="button" aria-pressed={filter === f} onClick={() => setFilter(f)}>
                {t(`students.filters.${f}`)}
              </button>
            ))}
          </div>
        </div>

        <QueryState query={students}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('students.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('students.cols.student')}</th>
                      <th>{t('students.cols.university')}</th>
                      <th className="hide-sm">{t('students.cols.agent')}</th>
                      <th>{t('students.cols.installments')}</th>
                      <th className="hide-sm">{t('students.cols.nextDue')}</th>
                      <th aria-hidden="true" />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((s) => (
                      <StudentRow key={s.id} student={s} onOpen={() => void navigate(`/students/${s.id}`)} />
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>
    </>
  )
}

function StudentRow({ student: s, onOpen }: { student: StudentListItem; onOpen: () => void }) {
  const { t, i18n } = useTranslation()
  return (
    <tr className="clickable" onClick={onOpen}>
      <td>
        <div className="who">
          <span className="avatar" aria-hidden="true">
            {s.fullName.trim().charAt(0)}
          </span>
          <div>
            <a href={`/students/${s.id}`} onClick={(e) => e.preventDefault()}>
              <b>{s.fullName}</b>
            </a>
            <small>
              <span dir="ltr">{s.code}</span>
              {s.nationality && ` · ${s.nationality}`}
            </small>
          </div>
          <ContactButtons phone={s.phone} name={s.fullName} />
          {s.missingPapers > 0 && <span className="pill warn">{t('applications.papersList.missingCount', { count: s.missingPapers })}</span>}
        </div>
      </td>
      <td>{s.universities.length > 0 ? s.universities.join('، ') : <span className="muted">{t('students.notEnrolled')}</span>}</td>
      <td className="hide-sm">{s.agent ? s.agent.name : <span className="pill muted">{t('students.direct')}</span>}</td>
      <td>
        {s.pendingReview > 0 ? (
          <span className="pill info">{t('students.pendingCount', { count: s.pendingReview })}</span>
        ) : s.missingReceipts > 0 ? (
          <span className="pill warn">{t('students.missingCount', { count: s.missingReceipts })}</span>
        ) : s.nextDueOn ? (
          <span className="pill muted">{t('students.upToDate')}</span>
        ) : s.installments > 0 ? (
          <span className="pill ok">{t('students.allPaid')}</span>
        ) : s.universities.length > 0 ? (
          <span className="muted">{t('students.noPlan')}</span>
        ) : null}
      </td>
      <td className="hide-sm">{s.nextDueOn ? formatDate(s.nextDueOn, i18n.language, { withYear: true }) : '—'}</td>
      <td className="chev" aria-hidden="true">
        ›
      </td>
    </tr>
  )
}
