import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { usePortalStudents } from '../../applications/api'
import type { ApplicationStage } from '../../applications/types'
import { StagePill } from '../../applications/ui'
import QueryState from '../../components/QueryState'
import { formatDate } from '../../lib/format'
import PortalPageHead from './PortalPageHead'

export default function PortalStudentsPage() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const students = usePortalStudents()

  return (
    <>
      <PortalPageHead title={t('portal.nav.students')} subtitle={t('portal.students.subtitle')} />
      <section className="card">
        <div className="pane-head">
          <p>{t('portal.students.explainer')}</p>
          <Link to="/portal/students/new" className="btn primary sm">
            + {t('students.add')}
          </Link>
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
                      <th className="hide-sm">{t('students.passport')}</th>
                      <th>{t('applications.title')}</th>
                      <th className="hide-sm">{t('portal.students.added')}</th>
                      <th aria-hidden="true" />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((s) => (
                      <tr key={s.id} className="clickable" onClick={() => void navigate(`/portal/students/${s.id}`)}>
                        <td>
                          <div className="who">
                            <span className="avatar hide-sm" aria-hidden="true">
                              {s.fullName.trim().charAt(0)}
                            </span>
                            <div>
                              <Link to={`/portal/students/${s.id}`} onClick={(e) => e.stopPropagation()}>
                                <b>{s.fullName}</b>
                              </Link>
                              <small className="code">
                                <bdi dir="ltr">{s.code}</bdi>
                              </small>
                            </div>
                            {s.missingPapers > 0 && (
                              <span className="pill warn">{t('applications.papersList.missingCount', { count: s.missingPapers })}</span>
                            )}
                          </div>
                        </td>
                        <td className="hide-sm">{s.passportNumber ? <bdi dir="ltr">{s.passportNumber}</bdi> : '—'}</td>
                        <td>
                          {s.stages.length > 0 ? <Stages stages={s.stages} /> : <span className="muted">{t('portal.students.noApplications')}</span>}
                        </td>
                        <td className="hide-sm">{formatDate(s.createdAt, i18n.language, { withYear: true })}</td>
                        <td className="chev" aria-hidden="true">
                          ›
                        </td>
                      </tr>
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

/** Every stage their applications are at, so an acceptance isn't hidden behind a newer application. */
function Stages({ stages }: { stages: ApplicationStage[] }) {
  return (
    <span className="stages">
      {[...new Set(stages)].map((stage) => {
        const count = stages.filter((s) => s === stage).length
        return (
          <span key={stage}>
            <StagePill stage={stage} />
            {count > 1 && <small className="muted"> ×{count}</small>}
          </span>
        )
      })}
    </span>
  )
}
