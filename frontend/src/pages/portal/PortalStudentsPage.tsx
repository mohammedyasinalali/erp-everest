import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { usePortalStudents } from '../../applications/api'
import { StagePill } from '../../applications/ui'
import QueryState from '../../components/QueryState'
import { formatDate } from '../../lib/format'
import PortalPageHead from './PortalPageHead'
import PortalStudentFormDialog from './PortalStudentFormDialog'

export default function PortalStudentsPage() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const students = usePortalStudents()
  const [adding, setAdding] = useState(false)

  return (
    <>
      <PortalPageHead title={t('portal.nav.students')} subtitle={t('portal.students.subtitle')} />
      <section className="card">
        <div className="pane-head">
          <p>{t('portal.students.explainer')}</p>
          <button type="button" className="btn primary sm" onClick={() => setAdding(true)}>
            + {t('students.add')}
          </button>
        </div>
        <QueryState query={students}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('portal.students.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('students.cols.student')}</th>
                      <th>{t('students.passport')}</th>
                      <th>{t('applications.title')}</th>
                      <th className="hide-sm">{t('portal.students.added')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((s) => (
                      <tr key={s.id}>
                        <td>
                          <Link to={`/portal/students/${s.id}`}>
                            <b>{s.fullName}</b>
                          </Link>
                          <small className="muted" dir="ltr">
                            {' '}
                            {s.code}
                          </small>
                        </td>
                        <td dir="ltr">{s.passportNumber ?? '—'}</td>
                        <td>
                          {s.latestStage ? (
                            <>
                              <StagePill stage={s.latestStage} />
                              {s.applications > 1 && <small className="muted"> +{s.applications - 1}</small>}
                            </>
                          ) : (
                            <span className="muted">{t('portal.students.noApplications')}</span>
                          )}
                        </td>
                        <td className="hide-sm">{formatDate(s.createdAt, i18n.language, { withYear: true })}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>
      <PortalStudentFormDialog
        open={adding}
        onClose={() => setAdding(false)}
        onSaved={(s) => {
          setAdding(false)
          void navigate(`/portal/students/${s.id}`)
        }}
      />
    </>
  )
}
