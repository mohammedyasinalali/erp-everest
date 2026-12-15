import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import QueryState from '../../components/QueryState'
import { formatMoney } from '../../lib/format'
import { useMine } from '../../treasury/api'
import Movements from './Movements'

/** What an employee holds for the company, and what's been sent to them to confirm (R07-02). */
export default function MinePage() {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const query = useMine()
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('treasury.mine.title')}</h1>
          <p>{t('treasury.mine.subtitle')}</p>
        </div>
      </div>
      <QueryState query={query}>
        {(mine) => (
          <>
            <section className="card" aria-labelledby="mine-incoming">
              <h2 id="mine-incoming">{t('treasury.mine.incoming')}</h2>
              <Movements
                rows={mine.incoming}
                rights={{ holds: mine.locations.map((l) => l.id), me: state.user?.id ?? '', supervise: false, record: false }}
                empty={t('treasury.mine.nothingIncoming')}
              />
            </section>
            <section className="card" aria-labelledby="mine-held">
              <h2 id="mine-held">{t('treasury.mine.held')}</h2>
              {mine.locations.length === 0 ? (
                <p className="empty">{t('treasury.mine.none')}</p>
              ) : (
                <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 8 }}>
                  {mine.locations.map((l) => (
                    <li key={l.id}>
                      <Link to={`/treasury/locations/${l.id}`}>{l.name}</Link>
                      {' · '}
                      <span dir="ltr">{formatMoney({ amount: l.balance, currency: l.currency }, i18n.language)}</span>
                      {!l.closedOn && !l.countedToday && <span className="pill warn">{t('treasury.mine.countToday')}</span>}
                    </li>
                  ))}
                </ul>
              )}
            </section>
          </>
        )}
      </QueryState>
    </>
  )
}
