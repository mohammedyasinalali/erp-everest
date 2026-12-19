import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { useDepartures } from '../../departures/api'
import { departurePill, departureState, type DepartureStatus } from '../../departures/types'
import { formatDate } from '../../lib/format'

const filters: (DepartureStatus | '')[] = ['Open', 'Completed', 'Cancelled', '']

/**
 * Employees leaving (R09-04): each has a file where the management decides on their account, and which closes once
 * what they hold was given back and their work handed over.
 */
export default function DeparturesPage() {
  const { t, i18n } = useTranslation()
  const [status, setStatus] = useState<DepartureStatus | ''>('Open')
  const list = useDepartures(status)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('departures.title')}</h1>
          <p>{t('departures.subtitle')}</p>
        </div>
        <label className="field" style={{ margin: 0 }}>
          <span className="sr-only">{t('departures.filter')}</span>
          <select aria-label={t('departures.filter')} value={status} onChange={(e) => setStatus(e.target.value as DepartureStatus | '')}>
            {filters.map((f) => (
              <option key={f} value={f}>
                {t(`departures.filters.${f || 'All'}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <QueryState query={list}>
        {(rows) => (
          <section className="card">
            {rows.length === 0 ? (
              <p className="empty">{t('departures.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('departures.employee')}</th>
                      <th>{t('departures.lastDay')}</th>
                      <th>{t('departures.account')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((d) => (
                      <tr key={d.id}>
                        <td>
                          <Link to={`/departures/${d.id}`}>
                            <bdi>{d.employee.name}</bdi>
                          </Link>
                          <div className="muted">{t(`departments.${d.department}`)}</div>
                        </td>
                        <td>{formatDate(d.lastDay, i18n.language, { withYear: true })}</td>
                        <td>
                          <span className={`pill ${departurePill(d)}`}>{t(`departures.states.${departureState(d)}`)}</span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        )}
      </QueryState>
    </>
  )
}
