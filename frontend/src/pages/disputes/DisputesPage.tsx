import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { useOpenDisputes } from '../../disputes/api'
import type { DisputeView } from '../../disputes/types'
import { ClaimsTable, ProtectionNote, ResolveDialog } from '../../disputes/ui'

/** Open source disputes the signed-in user settles (R03-03), oldest first. */
export default function DisputesPage() {
  const { t } = useTranslation()
  const query = useOpenDisputes()
  const [resolving, setResolving] = useState<DisputeView | null>(null)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('disputes.page.title')}</h1>
          <p>{t('disputes.page.subtitle')}</p>
        </div>
      </div>
      <QueryState query={query}>
        {(disputes) =>
          disputes.length === 0 ? (
            <section className="card">
              <p className="empty">{t('disputes.page.none')}</p>
            </section>
          ) : (
            disputes.map((d) => (
              <section key={d.id} className="card" aria-label={d.applicationCode}>
                <div className="pane-head">
                  <h2>
                    <Link to={`/applications/${d.applicationId}`}>
                      <bdi>{d.applicationCode}</bdi>
                    </Link>{' '}
                    · <bdi>{d.student.name}</bdi> · <bdi>{d.university}</bdi>
                  </h2>
                  <button type="button" className="btn primary" onClick={() => setResolving(d)}>
                    {t('disputes.resolve')}
                  </button>
                </div>
                {d.note && <p dir="auto">{d.note}</p>}
                <ProtectionNote dispute={d} />
                <ClaimsTable dispute={d} />
              </section>
            ))
          )
        }
      </QueryState>
      <ResolveDialog dispute={resolving} onClose={() => setResolving(null)} />
    </>
  )
}
