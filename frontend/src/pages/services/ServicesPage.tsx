import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { formatDate } from '../../lib/format'
import { useServiceWorklist } from '../../studentServices/api'

/** The follow-up team's list (R02-03): open services, soonest due first, and original documents not yet given back. */
export default function ServicesPage() {
  const { t, i18n } = useTranslation()
  const [mine, setMine] = useState(false)
  const query = useServiceWorklist(mine)
  const date = (d: string | null) => (d ? formatDate(d, i18n.language, { withYear: true }) : '—')

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('services.worklist.title')}</h1>
          <p>{t('services.worklist.subtitle')}</p>
        </div>
      </div>
      <div className="toolbar">
        <label>
          <input type="checkbox" checked={mine} onChange={(e) => setMine(e.target.checked)} /> {t('services.worklist.mine')}
        </label>
      </div>
      <QueryState query={query}>
        {(w) => (
          <>
            <section className="card" aria-labelledby="worklist-services">
              <h2 id="worklist-services">{t('services.worklist.open', { count: w.services.length })}</h2>
              {w.services.length === 0 ? (
                <p className="empty">{t('services.worklist.noneOpen')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('services.worklist.student')}</th>
                        <th>{t('services.kind')}</th>
                        <th>{t('services.assignedTo')}</th>
                        <th>{t('services.dueOn')}</th>
                        <th>{t('services.status')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {w.services.map((s) => (
                        <tr key={s.id}>
                          <td>
                            <Link to={`/students/${s.student.id}`}>{s.student.name}</Link>
                          </td>
                          <td>
                            {t(`services.kinds.${s.kind}`)}
                            {(s.description || s.university) && (
                              <div className="muted">{[s.description, s.university].filter(Boolean).join(' · ')}</div>
                            )}
                          </td>
                          <td>{s.assignedTo?.name ?? '—'}</td>
                          <td>
                            {date(s.dueOn)}
                            {s.late && <span className="pill warn"> {t('services.late')}</span>}
                          </td>
                          <td>
                            <span className="pill info">{t(`services.statuses.${s.status}`)}</span>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
            <section className="card" aria-labelledby="worklist-documents">
              <h2 id="worklist-documents">{t('services.worklist.held', { count: w.documents.length })}</h2>
              {w.documents.length === 0 ? (
                <p className="empty">{t('services.worklist.noneHeld')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('services.item')}</th>
                        <th>{t('services.receivedOn')}</th>
                        <th>{t('services.heldBy')}</th>
                        <th>{t('services.returnDue')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {w.documents.map((d) => (
                        <tr key={d.id}>
                          <td>
                            <Link to={`/students/${d.studentId}`}>{d.item}</Link>
                          </td>
                          <td>{date(d.receivedOn)}</td>
                          <td>{d.heldBy?.name ?? '—'}</td>
                          <td>
                            {date(d.returnDue)}
                            {d.overdue && <span className="pill rejected"> {t('services.overdue')}</span>}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          </>
        )}
      </QueryState>
    </>
  )
}
