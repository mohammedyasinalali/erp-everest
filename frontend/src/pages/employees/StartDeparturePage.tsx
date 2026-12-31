import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { useDepartureCandidates, type DepartureCandidate } from '../../employees/departure'
import { OpenDialog } from './DepartureCard'

/**
 * Starting a departure, for whoever the management gave the permission to (an HR employee, say) and who doesn't open
 * the employees' pages: choose the employee, give the last day. The decision on the account stays with the management.
 */
export default function StartDeparturePage() {
  const { t } = useTranslation()
  const candidates = useDepartureCandidates()
  const [chosen, setChosen] = useState<DepartureCandidate | null>(null)
  // Kept after the dialog closes, so its title doesn't empty while it fades out.
  const [last, setLast] = useState<DepartureCandidate | null>(null)
  const [started, setStarted] = useState<string | null>(null)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('departure.startTitle')}</h1>
          <p>{t('departure.startSubtitle')}</p>
        </div>
      </div>

      {started && (
        <p className="notice" role="status">
          {t('departure.started', { name: started })}
        </p>
      )}

      <section className="card">
        <QueryState query={candidates}>
          {(people) =>
            people.length === 0 ? (
              <p className="empty">{t('departure.startNone')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('departure.employee')}</th>
                      <th>{t('departure.department')}</th>
                      <th aria-hidden="true" />
                    </tr>
                  </thead>
                  <tbody>
                    {people.map((p) => (
                      <tr key={p.id}>
                        <td dir="auto">{p.name}</td>
                        <td>{t(`departments.${p.department}`)}</td>
                        <td style={{ textAlign: 'end' }}>
                          <button
                            type="button"
                            className="btn"
                            aria-label={`${t('departure.open')}: ${p.name}`}
                            onClick={() => {
                              setChosen(p)
                              setLast(p)
                            }}
                          >
                            {t('departure.open')}
                          </button>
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

      {last && (
        <OpenDialog
          employee={{ id: last.id, fullName: last.name, hiredOn: last.hiredOn }}
          open={chosen !== null}
          onClose={() => setChosen(null)}
          onOpened={() => setStarted(last.name)}
        />
      )}
    </>
  )
}
